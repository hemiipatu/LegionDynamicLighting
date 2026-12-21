/*
 * Lenovo Legion Spectrum keyboard protocol. See spectrum.h.
 */
#include "spectrum.h"

#include <string.h>

/* Response offsets: report ID, operation, length, unknown, then the payload. */
#define SP_RESP_PAYLOAD 4u

/* Key page responses list 3-byte items (index, key code) from byte 6. */
#define SP_KEY_PAGE_ITEMS 6u

static void request(uint8_t *buf, uint8_t op)
{
    memset(buf, 0, SP_REPORT_LEN);
    buf[0] = SP_REPORT_ID;
    buf[1] = op;
    buf[2] = 0xC0; /* SP_REPORT_LEN % 256, as Lenovo's software sends it */
    buf[3] = 0x03;
}

void sp_req_compatibility(uint8_t *buf)
{
    request(buf, SP_OP_COMPATIBILITY);
}

void sp_req_key_count(uint8_t *buf)
{
    request(buf, SP_OP_KEY_COUNT);
    buf[4] = 7;
}

void sp_req_key_page(uint8_t *buf, uint8_t row, bool extra)
{
    request(buf, SP_OP_KEY_PAGE);
    buf[4] = (uint8_t)(extra ? 8 : 7);
    buf[5] = row;
}

void sp_req_get_profile(uint8_t *buf)
{
    request(buf, SP_OP_GET_PROFILE);
}

void sp_req_get_effects(uint8_t *buf, uint8_t profile)
{
    request(buf, SP_OP_GET_EFFECTS);
    buf[4] = profile;
}

void sp_req_aurora(uint8_t *buf, bool start, uint8_t profile)
{
    request(buf, SP_OP_AURORA);
    buf[4] = (uint8_t)(start ? 1 : 2);
    buf[5] = profile;
}

size_t sp_req_bitmap(uint8_t *buf, const la_array *a)
{
    size_t n = 0;
    uint16_t id;
    uint8_t *p = buf + SP_HEADER_LEN;

    request(buf, SP_OP_AURORA_BITMAP);
    for (id = 0; id < a->lamp_count && n < SP_MAX_BITMAP_ITEMS; id++) {
        uint16_t code = a->lamps[id].key_code;
        la_color c = a->frame[id];

        if (code == 0) {
            continue;
        }
        /*
         * The intensity channel is ignored, as Microsoft's reference LampArray
         * devices do: lamps declare one intensity level and colour carries all.
         */
        p[0] = (uint8_t)(code & 0xFFu);
        p[1] = (uint8_t)(code >> 8);
        p[2] = c.r;
        p[3] = c.g;
        p[4] = c.b;
        p += 5;
        n++;
    }
    return n;
}

bool sp_resp_compatible(const uint8_t *buf)
{
    return buf[SP_RESP_PAYLOAD] == 0;
}

bool sp_resp_key_count(const uint8_t *buf, uint8_t *rows, uint8_t *cols)
{
    /* Payload: parameter, row count ("indexes"), keys per row. */
    uint8_t r = buf[SP_RESP_PAYLOAD + 1];
    uint8_t c = buf[SP_RESP_PAYLOAD + 2];

    if (r == 0 || c == 0 || r > SP_MAX_ROWS || c > SP_MAX_COLS) {
        return false;
    }
    *rows = r;
    *cols = c;
    return true;
}

void sp_resp_key_page(const uint8_t *buf, uint8_t cols, uint16_t *codes)
{
    uint8_t x;

    for (x = 0; x < cols && x < SP_MAX_COLS; x++) {
        const uint8_t *item = buf + SP_KEY_PAGE_ITEMS + 3u * x;
        codes[x] = (uint16_t)(item[1] | (item[2] << 8));
    }
}

uint8_t sp_resp_profile(const uint8_t *buf)
{
    return buf[SP_RESP_PAYLOAD];
}

/* Index of code in a->lamps, adding it if it is new. Returns -1 when full. */
static int find_or_add(la_array *a, uint16_t code, uint32_t *sum_x, uint32_t *sum_y,
                       uint16_t *cells, uint16_t limit)
{
    uint16_t i;

    for (i = 0; i < a->lamp_count; i++) {
        if (a->lamps[i].key_code == code) {
            return i;
        }
    }
    if (a->lamp_count >= limit) {
        return -1;
    }
    i = a->lamp_count++;
    memset(&a->lamps[i], 0, sizeof(a->lamps[i]));
    a->lamps[i].key_code = code;
    sum_x[i] = 0;
    sum_y[i] = 0;
    cells[i] = 0;
    return i;
}

uint16_t sp_build_lamps(const sp_keymap *km, const sp_geometry *geo, la_array *a)
{
    /* Sums of cell centres per lamp, to place keys that span several cells. */
    uint32_t sum_x[LA_MAX_LAMPS];
    uint32_t sum_y[LA_MAX_LAMPS];
    uint16_t cells[LA_MAX_LAMPS];

    uint16_t limit = (uint16_t)(LA_MAX_LAMPS < SP_MAX_BITMAP_ITEMS ? LA_MAX_LAMPS
                                                                   : SP_MAX_BITMAP_ITEMS);
    bool has_extra = false;
    sp_layout layout;
    uint32_t grid_rows;
    uint32_t pitch_x;
    uint32_t pitch_y;
    uint16_t key_lamps;
    uint16_t i;
    uint8_t x;
    uint8_t y;

    a->lamp_count = 0;
    a->width_um = geo->width_um;
    a->height_um = geo->height_um;
    a->depth_um = geo->depth_um;
    a->kind = LA_KIND_KEYBOARD;
    a->min_update_us = geo->update_interval_us;

    if (km->rows == 0 || km->cols == 0 || km->rows > SP_MAX_ROWS || km->cols > SP_MAX_COLS) {
        return 0;
    }
    for (x = 0; x < km->cols; x++) {
        if (km->extra[x] != 0) {
            has_extra = true;
        }
    }
    layout = sp_detect_layout(km);

    /* Extra lamps get their own row under the keys. */
    grid_rows = km->rows + (has_extra ? 1u : 0u);
    pitch_x = geo->width_um / km->cols;
    pitch_y = geo->height_um / grid_rows;

    for (y = 0; y < km->rows; y++) {
        for (x = 0; x < km->cols; x++) {
            uint16_t code = km->codes[y][x];
            int idx;

            if (code == 0) {
                continue;
            }
            idx = find_or_add(a, code, sum_x, sum_y, cells, limit);
            if (idx < 0) {
                continue;
            }
            sum_x[idx] += pitch_x * x + pitch_x / 2u;
            sum_y[idx] += pitch_y * y + pitch_y / 2u;
            cells[idx]++;
        }
    }
    key_lamps = a->lamp_count;

    for (x = 0; x < km->cols; x++) {
        uint16_t code = km->extra[x];
        int idx;

        if (code == 0) {
            continue;
        }
        idx = find_or_add(a, code, sum_x, sum_y, cells, limit);
        if (idx < 0 || idx < key_lamps) {
            continue; /* full, or already placed as a key */
        }
        sum_x[idx] += pitch_x * x + pitch_x / 2u;
        sum_y[idx] += pitch_y * km->rows + pitch_y / 2u;
        cells[idx]++;
    }

    for (i = 0; i < a->lamp_count; i++) {
        la_lamp *lamp = &a->lamps[i];
        uint16_t n = (uint16_t)(cells[i] ? cells[i] : 1u);

        lamp->x_um = sum_x[i] / n;
        lamp->y_um = sum_y[i] / n;
        lamp->z_um = 0;
        lamp->latency_us = geo->update_interval_us;
        /* Light bar, vent and logo lamps are accents wherever the map puts them. */
        if (i < key_lamps && lamp->key_code < SP_FIRST_ZONE_CODE) {
            lamp->purposes = LA_PURPOSE_CONTROL;
            lamp->input_binding = sp_input_binding(lamp->key_code, layout);
        } else {
            lamp->purposes = LA_PURPOSE_ACCENT;
            lamp->input_binding = 0u;
        }
    }
    return a->lamp_count;
}

/*
 * Key code to HID usage (Keyboard/Keypad page), for the Legion 7 Gen 7 and 8
 * keyboard. Key names and codes follow OpenRGB's table for this keyboard
 * (Controllers/LenovoControllers/LenovoDevices.h, US layout); the ISO and JIS
 * differences follow Lenovo Legion Toolkit's layouts. Sorted by code.
 */
typedef struct sp_binding {
    uint8_t code;
    uint8_t usage;
} sp_binding;

static const sp_binding bindings[] = {
    { 0x01, 0x29 }, /* Escape */
    { 0x02, 0x3A }, { 0x03, 0x3B }, { 0x04, 0x3C }, { 0x05, 0x3D }, /* F1 to F4 */
    { 0x06, 0x3E }, { 0x07, 0x3F }, { 0x08, 0x40 }, { 0x09, 0x41 }, /* F5 to F8 */
    { 0x0A, 0x42 }, { 0x0B, 0x43 }, { 0x0C, 0x44 }, { 0x0D, 0x45 }, /* F9 to F12 */
    { 0x0E, 0x49 }, /* Insert */
    { 0x0F, 0x46 }, /* Print Screen */
    { 0x10, 0x4C }, /* Delete */
    { 0x11, 0x4A }, /* Home */
    { 0x12, 0x4D }, /* End */
    { 0x13, 0x4B }, /* Page Up */
    { 0x14, 0x4E }, /* Page Down */
    { 0x16, 0x35 }, /* ` */
    { 0x17, 0x1E }, { 0x18, 0x1F }, { 0x19, 0x20 }, { 0x1A, 0x21 }, { 0x1B, 0x22 }, /* 1 to 5 */
    { 0x1C, 0x23 }, { 0x1D, 0x24 }, { 0x1E, 0x25 }, { 0x1F, 0x26 }, { 0x20, 0x27 }, /* 6 to 0 */
    { 0x21, 0x2D }, /* - */
    { 0x22, 0x2E }, /* = */
    { 0x26, 0x53 }, /* Num Lock */
    { 0x27, 0x54 }, /* Keypad / */
    { 0x28, 0x55 }, /* Keypad * */
    { 0x29, 0x56 }, /* Keypad - */
    { 0x38, 0x2A }, /* Backspace */
    { 0x40, 0x2B }, /* Tab */
    { 0x42, 0x14 }, { 0x43, 0x1A }, { 0x44, 0x08 }, { 0x45, 0x15 }, { 0x46, 0x17 }, /* Q W E R T */
    { 0x47, 0x1C }, { 0x48, 0x18 }, { 0x49, 0x0C }, { 0x4A, 0x12 }, { 0x4B, 0x13 }, /* Y U I O P */
    { 0x4C, 0x2F }, /* [ */
    { 0x4D, 0x30 }, /* ] */
    { 0x4E, 0x31 }, /* \ above Enter (US); see sp_input_binding for ISO and JIS */
    { 0x4F, 0x5F }, { 0x50, 0x60 }, { 0x51, 0x61 }, /* Keypad 7 8 9 */
    { 0x55, 0x39 }, /* Caps Lock */
    { 0x58, 0x07 }, /* D */
    { 0x59, 0x09 }, /* F */
    { 0x5A, 0x0A }, /* G */
    { 0x5B, 0x0E }, /* K */
    { 0x5C, 0x0F }, /* L */
    { 0x5D, 0x33 }, /* ; */
    { 0x5F, 0x34 }, /* ' */
    { 0x68, 0x57 }, /* Keypad + */
    { 0x6A, 0xE1 }, /* Left Shift */
    { 0x6D, 0x04 }, /* A */
    { 0x6E, 0x16 }, /* S */
    { 0x6F, 0x06 }, /* C */
    { 0x70, 0x19 }, /* V */
    { 0x71, 0x0B }, /* H */
    { 0x72, 0x0D }, /* J */
    { 0x73, 0x10 }, /* M */
    { 0x74, 0x36 }, /* , */
    { 0x75, 0x37 }, /* . */
    { 0x76, 0x38 }, /* / */
    { 0x77, 0x28 }, /* Enter */
    { 0x79, 0x5C }, { 0x7B, 0x5D }, { 0x7C, 0x5E }, /* Keypad 4 5 6 */
    { 0x7F, 0xE0 }, /* Left Control */
    { 0x82, 0x1D }, /* Z */
    { 0x83, 0x1B }, /* X */
    { 0x87, 0x05 }, /* B */
    { 0x88, 0x11 }, /* N */
    { 0x8D, 0xE5 }, /* Right Shift */
    { 0x8E, 0x59 }, { 0x90, 0x5A }, { 0x92, 0x5B }, /* Keypad 1 2 3 */
    { 0x96, 0xE3 }, /* Left Windows */
    { 0x97, 0xE2 }, /* Left Alt */
    { 0x98, 0x2C }, /* Space */
    { 0x9A, 0xE6 }, /* Right Alt */
    { 0x9B, 0xE4 }, /* Right Control */
    { 0x9C, 0x50 }, /* Left arrow */
    { 0x9D, 0x52 }, /* Up arrow */
    { 0x9F, 0x51 }, /* Down arrow */
    { 0xA1, 0x4F }, /* Right arrow */
    { 0xA3, 0x62 }, /* Keypad 0 */
    { 0xA5, 0x63 }, /* Keypad . */
    { 0xA7, 0x58 }, /* Keypad Enter */
    /* 0x80 is Fn, which has no HID usage. */
};

static bool keymap_has(const sp_keymap *km, uint16_t code)
{
    uint8_t x;
    uint8_t y;

    for (y = 0; y < km->rows && y < SP_MAX_ROWS; y++) {
        for (x = 0; x < km->cols && x < SP_MAX_COLS; x++) {
            if (km->codes[y][x] == code) {
                return true;
            }
        }
    }
    return false;
}

sp_layout sp_detect_layout(const sp_keymap *km)
{
    if (keymap_has(km, 0x60) || keymap_has(km, 0xA9) || keymap_has(km, 0xAA) || keymap_has(km, 0xAB)) {
        return SP_LAYOUT_JIS;
    }
    if (keymap_has(km, 0xA8)) {
        return SP_LAYOUT_ISO;
    }
    return SP_LAYOUT_ANSI;
}

uint8_t sp_input_binding(uint16_t code, sp_layout layout)
{
    size_t lo = 0;
    size_t hi = sizeof(bindings) / sizeof(bindings[0]);

    if (layout == SP_LAYOUT_ISO) {
        if (code == 0x4E) {
            return 0x64; /* \| beside Left Shift */
        }
        if (code == 0xA8) {
            return 0x32; /* #~ beside Enter */
        }
    } else if (layout == SP_LAYOUT_JIS) {
        switch (code) {
        case 0xA8: return 0x89; /* Yen, beside Backspace */
        case 0xA9: return 0x8B; /* Muhenkan */
        case 0xAA: return 0x8A; /* Henkan */
        case 0xAB: return 0x88; /* Katakana/Hiragana */
        case 0x4C: /* These move on JIS keyboards and the sources disagree */
        case 0x4D: /* on where, so they are left unbound rather than guessed. */
        case 0x4E:
        case 0x60:
            return 0;
        default:
            break;
        }
    }

    while (lo < hi) {
        size_t mid = lo + (hi - lo) / 2u;

        if (bindings[mid].code == code) {
            return bindings[mid].usage;
        }
        if (bindings[mid].code < code) {
            lo = mid + 1u;
        } else {
            hi = mid;
        }
    }
    return 0;
}
