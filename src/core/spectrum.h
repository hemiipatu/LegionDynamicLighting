/*
 * Lenovo Legion "Spectrum" per-key RGB keyboard protocol: packet building and
 * parsing, and turning the keyboard's key map into a LampArray lamp table.
 *
 * The keyboard (ITE controller, USB VID 048D) takes 960-byte feature reports
 * with report ID 7 on a vendor-defined HID collection. The packet layouts are
 * the ones Lenovo Legion Toolkit uses (LenovoLegionToolkit.Lib/Native.cs).
 *
 * Portable C with no Windows dependencies.
 */
#ifndef LDL_SPECTRUM_H
#define LDL_SPECTRUM_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#include "lamparray.h"

#ifdef __cplusplus
extern "C" {
#endif

#define SP_VENDOR_ID   0x048Du
#define SP_REPORT_ID   7u
#define SP_REPORT_LEN  960u

/* Operation codes (byte 1 of every packet). */
#define SP_OP_KEY_COUNT     0xC4u
#define SP_OP_KEY_PAGE      0xC5u
#define SP_OP_SET_PROFILE   0xC8u
#define SP_OP_GET_PROFILE   0xCAu
#define SP_OP_AURORA        0xD0u
#define SP_OP_COMPATIBILITY 0xD1u
#define SP_OP_AURORA_BITMAP 0xA1u

/* Size of the packet header: report ID, operation, length, tail. */
#define SP_HEADER_LEN 4u

/* Keys per key-map row, and rows this code accepts. */
#define SP_MAX_COLS 32u
#define SP_MAX_ROWS 16u

/*
 * Codes from here up are lamps that are not keys: the light bar (0x1F5 to 0x1FE),
 * vents (0x3E9 to 0x3F0) and logo (0x5DD) on the Legion 7 Gen 7. The keyboard puts
 * most of them in its key grid, beside the keys they are near.
 */
#define SP_FIRST_ZONE_CODE 0x100u

/* Key colours that fit in one Aurora bitmap packet (5 bytes each). */
#define SP_MAX_BITMAP_ITEMS ((SP_REPORT_LEN - SP_HEADER_LEN) / 5u)

/* The keyboard's key map: a grid of key codes plus a row of extra lamps. */
typedef struct sp_keymap {
    uint8_t rows;
    uint8_t cols;
    uint16_t codes[SP_MAX_ROWS][SP_MAX_COLS]; /* 0 where there is no key */
    uint16_t extra[SP_MAX_COLS];              /* lamps outside the key grid */
} sp_keymap;

/* Keyboard layouts, told apart by the key codes the keyboard reports. */
typedef enum sp_layout {
    SP_LAYOUT_ANSI = 0, /* US */
    SP_LAYOUT_ISO,      /* UK and most of Europe: extra key 0xA8 */
    SP_LAYOUT_JIS       /* Japanese: extra keys 0x60 and 0xA9 to 0xAB */
} sp_layout;

/* Physical layout used to place lamps, in micrometres. */
typedef struct sp_geometry {
    uint32_t width_um;
    uint32_t height_um;
    uint32_t depth_um;
    uint32_t update_interval_us;
} sp_geometry;

/* Requests. Each fills a whole SP_REPORT_LEN buffer. */
void sp_req_compatibility(uint8_t *buf);
void sp_req_key_count(uint8_t *buf);
void sp_req_key_page(uint8_t *buf, uint8_t row, bool extra);
void sp_req_get_profile(uint8_t *buf);

/* The keyboard's stored profiles are numbered 1 to 6. */
#define SP_FIRST_PROFILE 1
#define SP_LAST_PROFILE  6
#define SP_IS_PROFILE(p) ((p) >= SP_FIRST_PROFILE && (p) <= SP_LAST_PROFILE)

/* Switches the keyboard to one of its stored profiles. */
void sp_req_set_profile(uint8_t *buf, uint8_t profile);
void sp_req_aurora(uint8_t *buf, bool start, uint8_t profile);

/*
 * Fills an Aurora bitmap packet with the colour of every lamp in the last
 * complete frame. Returns how many lamps were written.
 */
size_t sp_req_bitmap(uint8_t *buf, const la_array *a);

/* Responses. Each reads a whole SP_REPORT_LEN buffer from GetFeature. */
bool sp_resp_compatible(const uint8_t *buf);
bool sp_resp_key_count(const uint8_t *buf, uint8_t *rows, uint8_t *cols);
void sp_resp_key_page(const uint8_t *buf, uint8_t cols, uint16_t *codes);
uint8_t sp_resp_profile(const uint8_t *buf);

/* Works out the layout from the key codes in the key map. */
sp_layout sp_detect_layout(const sp_keymap *km);

/*
 * HID usage (Keyboard/Keypad page 0x07) of the key with this code on this
 * layout, or 0 for a lamp that is not a key, the Fn key, or an unknown code.
 * Windows uses it to find the lamp under a given key.
 */
uint8_t sp_input_binding(uint16_t code, sp_layout layout);

/*
 * Builds the lamp table in a from the key map: one lamp per distinct key code,
 * placed at the centre of the grid cells it covers. Extra lamps go in a row
 * below the keys. Returns the number of lamps, 0 if the map holds no keys.
 */
uint16_t sp_build_lamps(const sp_keymap *km, const sp_geometry *geo, la_array *a);

#ifdef __cplusplus
}
#endif

#endif /* LDL_SPECTRUM_H */
