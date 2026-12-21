/*
 * Unit tests for the portable core (src/core). Runs on any C11 compiler:
 *   make -C tests
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "lamparray.h"
#include "spectrum.h"

static int failures;
static int checks;

#define CHECK(cond)                                                          \
    do {                                                                     \
        checks++;                                                            \
        if (!(cond)) {                                                       \
            failures++;                                                      \
            fprintf(stderr, "%s:%d: CHECK failed: %s\n", __FILE__, __LINE__, \
                    #cond);                                                  \
        }                                                                    \
    } while (0)

static uint16_t rd16(const uint8_t *p)
{
    return (uint16_t)(p[0] | (p[1] << 8));
}

static uint32_t rd32(const uint8_t *p)
{
    return (uint32_t)p[0] | ((uint32_t)p[1] << 8) | ((uint32_t)p[2] << 16) |
           ((uint32_t)p[3] << 24);
}

/*
 * Walks a HID report descriptor and adds up the feature report bits per
 * report ID, the way the HID parser does, so the byte offsets the code uses
 * are checked against the descriptor rather than against themselves.
 */
static void feature_bits(const uint8_t *d, size_t len, uint32_t bits[256], int *depth_out)
{
    uint32_t report_size = 0;
    uint32_t report_count = 0;
    uint8_t report_id = 0;
    int depth = 0;
    size_t i = 0;

    memset(bits, 0, 256 * sizeof(bits[0]));
    while (i < len) {
        uint8_t prefix = d[i];
        size_t size = (size_t)(prefix & 0x03u);
        uint32_t value = 0;
        size_t k;

        if (size == 3) {
            size = 4;
        }
        for (k = 0; k < size && i + 1 + k < len; k++) {
            value |= (uint32_t)d[i + 1 + k] << (8 * k);
        }
        switch (prefix & 0xFCu) {
        case 0x74: report_size = value; break;
        case 0x94: report_count = value; break;
        case 0x84: report_id = (uint8_t)value; break;
        case 0xB0: bits[report_id] += report_size * report_count; break;
        case 0xA0: depth++; break;
        case 0xC0: depth--; break;
        default: break;
        }
        i += 1 + size;
    }
    *depth_out = depth;
}

static void test_descriptor(void)
{
    uint32_t bits[256];
    int depth;

    feature_bits(la_report_descriptor, la_report_descriptor_len, bits, &depth);
    CHECK(depth == 0);
    CHECK(la_report_descriptor[0] == 0x05 && la_report_descriptor[1] == 0x59);
    /* Each length constant includes the report ID byte. */
    CHECK(bits[LA_REPORT_ID_ARRAY_ATTRIBUTES] == 8u * (LA_ARRAY_ATTRIBUTES_LEN - 1));
    CHECK(bits[LA_REPORT_ID_LAMP_ATTR_REQUEST] == 8u * (LA_LAMP_ATTR_REQUEST_LEN - 1));
    CHECK(bits[LA_REPORT_ID_LAMP_ATTR_RESPONSE] == 8u * (LA_LAMP_ATTR_RESPONSE_LEN - 1));
    CHECK(bits[LA_REPORT_ID_MULTI_UPDATE] == 8u * (LA_MULTI_UPDATE_LEN - 1));
    CHECK(bits[LA_REPORT_ID_RANGE_UPDATE] == 8u * (LA_RANGE_UPDATE_LEN - 1));
    CHECK(bits[LA_REPORT_ID_CONTROL] == 8u * (LA_CONTROL_LEN - 1));
    CHECK(bits[0] == 0);
}

/* A 3 x 4 key map: a wide key (code 9) spans two cells; one extra lamp. */
static void sample_keymap(sp_keymap *km)
{
    memset(km, 0, sizeof(*km));
    km->rows = 3;
    km->cols = 4;
    km->codes[0][0] = 1; km->codes[0][1] = 2; km->codes[0][2] = 3; km->codes[0][3] = 4;
    km->codes[1][0] = 5; km->codes[1][1] = 6; km->codes[1][2] = 0; km->codes[1][3] = 7;
    km->codes[2][0] = 8; km->codes[2][1] = 9; km->codes[2][2] = 9; km->codes[2][3] = 10;
    km->extra[2] = 200;
}

static const sp_geometry geo = { 400000, 120000, 2000, 33000 };

static void test_build_lamps(la_array *a)
{
    sp_keymap km;
    uint16_t n;

    sample_keymap(&km);
    n = sp_build_lamps(&km, &geo, a);
    la_reset(a);

    CHECK(n == 11); /* 10 distinct keys + 1 extra */
    CHECK(a->lamp_count == 11);
    CHECK(a->kind == LA_KIND_KEYBOARD);
    CHECK(a->width_um == 400000 && a->height_um == 120000);

    /* 4 columns of 100 mm and 4 rows (3 + extra) of 30 mm. */
    CHECK(a->lamps[0].key_code == 1);
    CHECK(a->lamps[0].x_um == 50000 && a->lamps[0].y_um == 15000);
    /* Key 9 covers columns 1 and 2 of row 2: centred between them. */
    CHECK(a->lamps[8].key_code == 9);
    CHECK(a->lamps[8].x_um == 200000 && a->lamps[8].y_um == 75000);
    CHECK(a->lamps[8].purposes == LA_PURPOSE_CONTROL);
    /* The extra lamp sits in the row below the keys. */
    CHECK(a->lamps[10].key_code == 200);
    CHECK(a->lamps[10].x_um == 250000 && a->lamps[10].y_um == 105000);
    CHECK(a->lamps[10].purposes == LA_PURPOSE_ACCENT);
    CHECK(a->autonomous);
}

static void test_zone_lamps_in_the_grid_are_accents(void)
{
    la_array *a = calloc(1, sizeof(*a));
    sp_keymap km;

    /* As on the Legion 7 Gen 7: vent and light bar lamps beside the keys. */
    memset(&km, 0, sizeof(km));
    km.rows = 2;
    km.cols = 3;
    km.codes[0][0] = 0x3E9; km.codes[0][1] = 0x42; km.codes[0][2] = 0x3EF; /* vent, Q, vent */
    km.codes[1][0] = 0x1F5; km.codes[1][1] = 0x6D; km.codes[1][2] = 0x1FD; /* bar, A, bar */
    km.extra[1] = 0x5DD;                                                    /* logo */

    CHECK(a != NULL);
    if (a == NULL) {
        return;
    }
    CHECK(sp_build_lamps(&km, &geo, a) == 7);
    CHECK(a->lamps[0].key_code == 0x3E9 && a->lamps[0].purposes == LA_PURPOSE_ACCENT && a->lamps[0].input_binding == 0);
    CHECK(a->lamps[1].key_code == 0x42 && a->lamps[1].purposes == LA_PURPOSE_CONTROL && a->lamps[1].input_binding == 0x14);
    CHECK(a->lamps[2].purposes == LA_PURPOSE_ACCENT);
    CHECK(a->lamps[3].key_code == 0x1F5 && a->lamps[3].purposes == LA_PURPOSE_ACCENT);
    CHECK(a->lamps[4].key_code == 0x6D && a->lamps[4].purposes == LA_PURPOSE_CONTROL && a->lamps[4].input_binding == 0x04);
    CHECK(a->lamps[5].purposes == LA_PURPOSE_ACCENT);
    CHECK(a->lamps[6].key_code == 0x5DD && a->lamps[6].purposes == LA_PURPOSE_ACCENT);
    /* Positions do not change: the zones stay where the map puts them. */
    CHECK(a->lamps[3].y_um > a->lamps[0].y_um);
    free(a);
}

static void test_build_lamps_rejects_bad_maps(void)
{
    la_array *a = calloc(1, sizeof(*a));
    sp_keymap km;

    memset(&km, 0, sizeof(km));
    CHECK(sp_build_lamps(&km, &geo, a) == 0);
    km.rows = SP_MAX_ROWS + 1;
    km.cols = 4;
    CHECK(sp_build_lamps(&km, &geo, a) == 0);
    km.rows = 2; /* rows and cols fine, but no keys */
    CHECK(sp_build_lamps(&km, &geo, a) == 0);
    free(a);
}

static void test_get_features(la_array *a)
{
    uint8_t buf[64];
    size_t n;
    uint16_t id;

    n = la_get_feature(a, LA_REPORT_ID_ARRAY_ATTRIBUTES, buf, sizeof(buf));
    CHECK(n == LA_ARRAY_ATTRIBUTES_LEN);
    CHECK(buf[0] == LA_REPORT_ID_ARRAY_ATTRIBUTES);
    CHECK(rd16(buf + 1) == 11);
    CHECK(rd32(buf + 3) == 400000);
    CHECK(rd32(buf + 7) == 120000);
    CHECK(rd32(buf + 11) == 2000);
    CHECK(rd32(buf + 15) == LA_KIND_KEYBOARD);
    CHECK(rd32(buf + 19) == 33000);

    /* Too short, and unknown IDs, are refused. */
    CHECK(la_get_feature(a, LA_REPORT_ID_ARRAY_ATTRIBUTES, buf, LA_ARRAY_ATTRIBUTES_LEN - 1) == 0);
    CHECK(la_get_feature(a, LA_REPORT_ID_MULTI_UPDATE, buf, sizeof(buf)) == 0);
    CHECK(la_get_feature(a, 99, buf, sizeof(buf)) == 0);

    /* Lamp attributes walk the lamps in order and wrap. */
    for (id = 0; id < 11; id++) {
        n = la_get_feature(a, LA_REPORT_ID_LAMP_ATTR_RESPONSE, buf, sizeof(buf));
        CHECK(n == LA_LAMP_ATTR_RESPONSE_LEN);
        CHECK(rd16(buf + 1) == id);
    }
    n = la_get_feature(a, LA_REPORT_ID_LAMP_ATTR_RESPONSE, buf, sizeof(buf));
    CHECK(rd16(buf + 1) == 0);

    /* A request report selects the lamp; out of range selects lamp 0. */
    buf[0] = LA_REPORT_ID_LAMP_ATTR_REQUEST; buf[1] = 8; buf[2] = 0;
    CHECK(la_set_feature(a, buf, LA_LAMP_ATTR_REQUEST_LEN) == LA_RESULT_OK);
    n = la_get_feature(a, LA_REPORT_ID_LAMP_ATTR_RESPONSE, buf, sizeof(buf));
    CHECK(rd16(buf + 1) == 8);
    CHECK(rd32(buf + 3) == 200000);    /* X */
    CHECK(rd32(buf + 7) == 75000);     /* Y */
    CHECK(rd32(buf + 15) == 33000);    /* latency */
    CHECK(rd32(buf + 19) == LA_PURPOSE_CONTROL);
    CHECK(buf[23] == 0xFF && buf[24] == 0xFF && buf[25] == 0xFF);
    CHECK(buf[26] == 1 && buf[27] == 1);

    buf[0] = LA_REPORT_ID_LAMP_ATTR_REQUEST; buf[1] = 0x34; buf[2] = 0x12;
    CHECK(la_set_feature(a, buf, LA_LAMP_ATTR_REQUEST_LEN) == LA_RESULT_OK);
    n = la_get_feature(a, LA_REPORT_ID_LAMP_ATTR_RESPONSE, buf, sizeof(buf));
    CHECK(rd16(buf + 1) == 0);
}

static void multi_update(uint8_t *buf, uint8_t count, uint8_t flags, const uint16_t *ids,
                         const la_color *colors)
{
    uint8_t n;

    memset(buf, 0, LA_MULTI_UPDATE_LEN);
    buf[0] = LA_REPORT_ID_MULTI_UPDATE;
    buf[1] = count;
    buf[2] = flags;
    for (n = 0; n < count; n++) {
        buf[3 + 2 * n] = (uint8_t)(ids[n] & 0xFF);
        buf[4 + 2 * n] = (uint8_t)(ids[n] >> 8);
        buf[19 + 4 * n] = colors[n].r;
        buf[20 + 4 * n] = colors[n].g;
        buf[21 + 4 * n] = colors[n].b;
        buf[22 + 4 * n] = colors[n].i;
    }
}

static void test_updates(la_array *a)
{
    uint8_t buf[LA_MULTI_UPDATE_LEN];
    uint16_t ids[2] = { 3, 500 }; /* 500 is outside the array and ignored */
    la_color colors[2] = { { 10, 20, 30, 1 }, { 1, 2, 3, 1 } };
    la_color red = { 255, 0, 0, 1 };

    /* Control report: leave autonomous mode once; repeating it is a no-op. */
    buf[0] = LA_REPORT_ID_CONTROL; buf[1] = 0;
    CHECK(la_set_feature(a, buf, LA_CONTROL_LEN) == LA_RESULT_MODE_CHANGED);
    CHECK(!a->autonomous);
    CHECK(la_set_feature(a, buf, LA_CONTROL_LEN) == LA_RESULT_OK);

    /* Without the complete flag the frame is only staged. */
    multi_update(buf, 2, 0, ids, colors);
    CHECK(la_set_feature(a, buf, LA_MULTI_UPDATE_LEN) == LA_RESULT_OK);
    CHECK(a->staged[3].r == 10 && a->staged[3].g == 20 && a->staged[3].b == 30);
    CHECK(a->frame[3].r == 0);

    multi_update(buf, 1, LA_UPDATE_COMPLETE, ids, colors);
    CHECK(la_set_feature(a, buf, LA_MULTI_UPDATE_LEN) == LA_RESULT_FRAME_READY);
    CHECK(a->frame[3].r == 10 && a->frame[3].b == 30);

    /* More than 8 lamps, or a short buffer, is refused. */
    multi_update(buf, 1, 0, ids, colors);
    buf[1] = 9;
    CHECK(la_set_feature(a, buf, LA_MULTI_UPDATE_LEN) == LA_RESULT_BAD_REPORT);
    CHECK(la_set_feature(a, buf, LA_MULTI_UPDATE_LEN - 1) == LA_RESULT_BAD_REPORT);

    /* Range update over lamps 0..10. */
    memset(buf, 0, sizeof(buf));
    buf[0] = LA_REPORT_ID_RANGE_UPDATE;
    buf[1] = LA_UPDATE_COMPLETE;
    buf[2] = 0; buf[3] = 0;   /* start */
    buf[4] = 10; buf[5] = 0;  /* end */
    buf[6] = red.r; buf[7] = red.g; buf[8] = red.b; buf[9] = red.i;
    CHECK(la_set_feature(a, buf, LA_RANGE_UPDATE_LEN) == LA_RESULT_FRAME_READY);
    CHECK(a->frame[0].r == 255 && a->frame[10].r == 255 && a->frame[3].g == 0);

    /* Ranges past the last lamp, or reversed, are refused. */
    buf[4] = 11;
    CHECK(la_set_feature(a, buf, LA_RANGE_UPDATE_LEN) == LA_RESULT_BAD_REPORT);
    buf[2] = 5; buf[4] = 4;
    CHECK(la_set_feature(a, buf, LA_RANGE_UPDATE_LEN) == LA_RESULT_BAD_REPORT);

    buf[0] = 42;
    CHECK(la_set_feature(a, buf, sizeof(buf)) == LA_RESULT_BAD_REPORT);
    CHECK(la_set_feature(a, buf, 0) == LA_RESULT_BAD_REPORT);
}

static void test_spectrum_requests(void)
{
    uint8_t buf[SP_REPORT_LEN];
    size_t i;
    int clean = 1;

    sp_req_key_page(buf, 5, true);
    CHECK(buf[0] == 7 && buf[1] == SP_OP_KEY_PAGE && buf[2] == 0xC0 && buf[3] == 3);
    CHECK(buf[4] == 8 && buf[5] == 5);
    for (i = 6; i < SP_REPORT_LEN; i++) {
        clean &= buf[i] == 0;
    }
    CHECK(clean);

    sp_req_key_page(buf, 2, false);
    CHECK(buf[4] == 7 && buf[5] == 2);
    sp_req_key_count(buf);
    CHECK(buf[1] == SP_OP_KEY_COUNT && buf[4] == 7);
    sp_req_compatibility(buf);
    CHECK(buf[1] == SP_OP_COMPATIBILITY && buf[4] == 0);
    sp_req_get_profile(buf);
    CHECK(buf[1] == SP_OP_GET_PROFILE);
    sp_req_aurora(buf, true, 3);
    CHECK(buf[1] == SP_OP_AURORA && buf[4] == 1 && buf[5] == 3);
    sp_req_aurora(buf, false, 3);
    CHECK(buf[4] == 2 && buf[5] == 3);
    {
        uint8_t small = 6;
        uint32_t large = 7;
        CHECK(SP_IS_PROFILE(small) && !SP_IS_PROFILE(large) && !SP_IS_PROFILE(0u) && SP_IS_PROFILE(1u));
    }
    sp_req_set_profile(buf, 4);
    CHECK(buf[0] == SP_REPORT_ID && buf[1] == SP_OP_SET_PROFILE && buf[2] == 0xC0 && buf[3] == 0x03 && buf[4] == 4 && buf[5] == 0);
}

static void test_spectrum_responses(void)
{
    uint8_t buf[SP_REPORT_LEN];
    uint16_t codes[SP_MAX_COLS];
    uint8_t rows = 0;
    uint8_t cols = 0;

    memset(buf, 0, sizeof(buf));
    CHECK(sp_resp_compatible(buf));
    buf[4] = 1;
    CHECK(!sp_resp_compatible(buf));

    memset(buf, 0, sizeof(buf));
    buf[5] = 9; /* rows */
    buf[6] = 22; /* keys per row */
    CHECK(sp_resp_key_count(buf, &rows, &cols));
    CHECK(rows == 9 && cols == 22);
    buf[6] = 33;
    CHECK(!sp_resp_key_count(buf, &rows, &cols));
    buf[6] = 0;
    CHECK(!sp_resp_key_count(buf, &rows, &cols));

    /* Items: index byte, then the key code little-endian, from byte 6. */
    memset(buf, 0, sizeof(buf));
    buf[6] = 0; buf[7] = 0x34; buf[8] = 0x12;
    buf[9] = 1; buf[10] = 0x05; buf[11] = 0x00;
    sp_resp_key_page(buf, 2, codes);
    CHECK(codes[0] == 0x1234 && codes[1] == 5);

    memset(buf, 0, sizeof(buf));
    buf[4] = 2;
    CHECK(sp_resp_profile(buf) == 2);
}

static void test_bitmap(la_array *a)
{
    uint8_t buf[SP_REPORT_LEN];
    size_t n;

    /* Frame from test_updates: everything red, lamp 3 included. */
    n = sp_req_bitmap(buf, a);
    CHECK(n == 11);
    CHECK(buf[0] == 7 && buf[1] == SP_OP_AURORA_BITMAP && buf[2] == 0xC0 && buf[3] == 3);
    CHECK(rd16(buf + 4) == 1 && buf[6] == 255 && buf[7] == 0 && buf[8] == 0);
    /* Lamp 10 is the extra lamp, key code 200, the 11th item. */
    CHECK(rd16(buf + 4 + 5 * 10) == 200 && buf[4 + 5 * 10 + 2] == 255);
    CHECK(buf[4 + 5 * 11] == 0 && buf[4 + 5 * 11 + 1] == 0);
}

static void test_bitmap_limit(void)
{
    la_array *a = calloc(1, sizeof(*a));
    sp_keymap km;
    uint8_t buf[SP_REPORT_LEN];
    uint8_t x;
    uint8_t y;
    uint16_t code = 1;

    /* 16 x 32 distinct keys is more than one bitmap packet holds. */
    memset(&km, 0, sizeof(km));
    km.rows = SP_MAX_ROWS;
    km.cols = SP_MAX_COLS;
    for (y = 0; y < km.rows; y++) {
        for (x = 0; x < km.cols; x++) {
            km.codes[y][x] = code++;
        }
    }
    CHECK(sp_build_lamps(&km, &geo, a) == SP_MAX_BITMAP_ITEMS);
    la_reset(a);
    CHECK(sp_req_bitmap(buf, a) == SP_MAX_BITMAP_ITEMS);
    CHECK(SP_HEADER_LEN + 5 * SP_MAX_BITMAP_ITEMS <= SP_REPORT_LEN);
    free(a);
}

static void test_input_bindings(la_array *a)
{
    sp_keymap km;
    uint8_t buf[64];

    /* Plain keys are the same on every layout. */
    CHECK(sp_input_binding(0x43, SP_LAYOUT_ANSI) == 0x1A);   /* W */
    CHECK(sp_input_binding(0x6D, SP_LAYOUT_ISO) == 0x04);    /* A */
    CHECK(sp_input_binding(0x01, SP_LAYOUT_JIS) == 0x29);    /* Escape */
    CHECK(sp_input_binding(0x98, SP_LAYOUT_ANSI) == 0x2C);   /* Space */
    CHECK(sp_input_binding(0x6A, SP_LAYOUT_ANSI) == 0xE1);   /* Left Shift */
    CHECK(sp_input_binding(0xA7, SP_LAYOUT_ANSI) == 0x58);   /* Keypad Enter */

    /* Keys that differ between layouts. */
    CHECK(sp_input_binding(0x4E, SP_LAYOUT_ANSI) == 0x31);
    CHECK(sp_input_binding(0x4E, SP_LAYOUT_ISO) == 0x64);
    CHECK(sp_input_binding(0xA8, SP_LAYOUT_ISO) == 0x32);
    CHECK(sp_input_binding(0xA8, SP_LAYOUT_ANSI) == 0);
    CHECK(sp_input_binding(0xA8, SP_LAYOUT_JIS) == 0x89);
    CHECK(sp_input_binding(0x4C, SP_LAYOUT_JIS) == 0);
    CHECK(sp_input_binding(0x4C, SP_LAYOUT_ISO) == 0x2F);

    /* Fn, codes with no key, and the logo, vents and light bar. */
    CHECK(sp_input_binding(0x80, SP_LAYOUT_ANSI) == 0);
    CHECK(sp_input_binding(0x00, SP_LAYOUT_ANSI) == 0);
    CHECK(sp_input_binding(0xFF, SP_LAYOUT_ANSI) == 0);
    CHECK(sp_input_binding(0x05DD, SP_LAYOUT_ISO) == 0);
    CHECK(sp_input_binding(0x01F7, SP_LAYOUT_ISO) == 0);

    /* Layout detection. */
    memset(&km, 0, sizeof(km));
    km.rows = 1;
    km.cols = 4;
    km.codes[0][0] = 0x43;
    CHECK(sp_detect_layout(&km) == SP_LAYOUT_ANSI);
    km.codes[0][1] = 0xA8;
    CHECK(sp_detect_layout(&km) == SP_LAYOUT_ISO);
    km.codes[0][2] = 0xAA;
    CHECK(sp_detect_layout(&km) == SP_LAYOUT_JIS);

    /* The lamp table carries the bindings: ISO, so 0x4E is the key by Left Shift. */
    memset(&km, 0, sizeof(km));
    km.rows = 1;
    km.cols = 4;
    km.codes[0][0] = 0x43;
    km.codes[0][1] = 0x4E;
    km.codes[0][2] = 0xA8;
    km.codes[0][3] = 0x80;
    km.extra[0] = 0x05DD;
    CHECK(sp_build_lamps(&km, &geo, a) == 5);
    la_reset(a);
    CHECK(a->lamps[0].input_binding == 0x1A);
    CHECK(a->lamps[1].input_binding == 0x64);
    CHECK(a->lamps[2].input_binding == 0x32);
    CHECK(a->lamps[3].input_binding == 0);
    CHECK(a->lamps[4].input_binding == 0);

    /* And the lamp attributes report sends it as its last byte. */
    buf[0] = LA_REPORT_ID_LAMP_ATTR_REQUEST; buf[1] = 1; buf[2] = 0;
    CHECK(la_set_feature(a, buf, LA_LAMP_ATTR_REQUEST_LEN) == LA_RESULT_OK);
    CHECK(la_get_feature(a, LA_REPORT_ID_LAMP_ATTR_RESPONSE, buf, sizeof(buf)) == LA_LAMP_ATTR_RESPONSE_LEN);
    CHECK(buf[28] == 0x64);
}

/* Reads one "row:" or "extra:" line's hex codes. Returns how many, 0 if it is malformed. */
static uint8_t read_codes(const char *p, uint16_t *codes)
{
    uint8_t n = 0;

    for (;;) {
        char *end;
        unsigned long code;

        p += strspn(p, " \r\n");
        if (*p == '\0') {
            return n;
        }
        code = strtoul(p, &end, 16);
        if (end == p || code > UINT16_MAX || n == SP_MAX_COLS) {
            return 0;
        }
        codes[n++] = (uint16_t)code;
        p = end;
    }
}

/* Reads the key map out of a keyboard report (see tests/keyboards). */
static bool read_report(const char *path, sp_keymap *km)
{
    char line[512];
    bool whole = false;
    bool good = true;
    FILE *f = fopen(path, "r");

    if (f == NULL) {
        return false;
    }
    memset(km, 0, sizeof(*km));
    while (good && fgets(line, sizeof(line), f) != NULL) {
        if (strncmp(line, "row:", 4) == 0) {
            uint8_t n = km->rows < SP_MAX_ROWS ? read_codes(line + 4, km->codes[km->rows]) : 0;

            good = n != 0 && (km->rows == 0 || n == km->cols);
            km->cols = n;
            km->rows++;
        } else if (strncmp(line, "extra:", 6) == 0) {
            whole = read_codes(line + 6, km->extra) == km->cols;
        }
    }
    fclose(f);
    return good && whole && km->rows != 0;
}

/* Prints the lamps the driver makes for the keyboard in a report, for comparing with its .lamps file. */
static int print_lamps(const char *path, la_array *a)
{
    static const sp_geometry deck = { 330000, 115000, 2000, 33000 }; /* the driver's defaults */
    sp_keymap km;
    uint16_t i;

    if (!read_report(path, &km) || sp_build_lamps(&km, &deck, a) == 0) {
        fprintf(stderr, "%s: no whole key map\n", path);
        return 1;
    }
    printf("# lamp, code, x and y in micrometres, HID usage of its key (00 for none)\n");
    for (i = 0; i < a->lamp_count; i++) {
        const la_lamp *lamp = &a->lamps[i];

        printf("%u %03X %u %u %02X\n", (unsigned)i, (unsigned)lamp->key_code, (unsigned)lamp->x_um,
               (unsigned)lamp->y_um, (unsigned)lamp->input_binding);
    }
    return 0;
}

int main(int argc, char **argv)
{
    la_array *a = calloc(1, sizeof(*a));

    if (a == NULL) {
        return 2;
    }
    if (argc == 3 && strcmp(argv[1], "lamps") == 0) {
        int result = print_lamps(argv[2], a);

        free(a);
        return result;
    }
    test_descriptor();
    test_build_lamps(a);
    test_zone_lamps_in_the_grid_are_accents();
    test_build_lamps_rejects_bad_maps();
    test_get_features(a);
    test_updates(a);
    test_spectrum_requests();
    test_spectrum_responses();
    test_bitmap(a);
    test_bitmap_limit();
    test_input_bindings(a);
    free(a);

    printf("%d checks, %d failed\n", checks, failures);
    return failures == 0 ? 0 : 1;
}
