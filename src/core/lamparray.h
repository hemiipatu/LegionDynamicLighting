/*
 * HID LampArray device model: the report descriptor, the lamp table and the
 * feature report handling that Windows Dynamic Lighting talks to.
 *
 * Portable C with no Windows dependencies, so it can be unit-tested anywhere.
 * Report layouts follow the Lighting and Illumination page (0x59) of the
 * HID Usage Tables 1.4. Every report buffer starts with its report ID.
 */
#ifndef LDL_LAMPARRAY_H
#define LDL_LAMPARRAY_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/* Feature report IDs. */
#define LA_REPORT_ID_ARRAY_ATTRIBUTES   1
#define LA_REPORT_ID_LAMP_ATTR_REQUEST  2
#define LA_REPORT_ID_LAMP_ATTR_RESPONSE 3
#define LA_REPORT_ID_MULTI_UPDATE       4
#define LA_REPORT_ID_RANGE_UPDATE       5
#define LA_REPORT_ID_CONTROL            6

/* Report lengths in bytes, including the report ID byte. */
#define LA_ARRAY_ATTRIBUTES_LEN   23
#define LA_LAMP_ATTR_REQUEST_LEN  3
#define LA_LAMP_ATTR_RESPONSE_LEN 29
#define LA_MULTI_UPDATE_LEN       51
#define LA_RANGE_UPDATE_LEN       10
#define LA_CONTROL_LEN            2

/* Lamps carried by one LampMultiUpdateReport. */
#define LA_MULTI_UPDATE_MAX 8

/* LampArrayKind values. */
#define LA_KIND_KEYBOARD 1

/* LampPurposes flags. */
#define LA_PURPOSE_CONTROL      0x01u
#define LA_PURPOSE_ACCENT       0x02u
#define LA_PURPOSE_BRANDING     0x04u
#define LA_PURPOSE_STATUS       0x08u
#define LA_PURPOSE_ILLUMINATION 0x10u
#define LA_PURPOSE_PRESENTATION 0x20u

/* LampUpdateFlags: the host has finished sending this frame. */
#define LA_UPDATE_COMPLETE 0x01u

/* Most lamps this model holds. The Spectrum keyboard reports fewer than 200. */
#define LA_MAX_LAMPS 256

typedef struct la_color {
    uint8_t r;
    uint8_t g;
    uint8_t b;
    uint8_t i;
} la_color;

typedef struct la_lamp {
    uint32_t x_um;
    uint32_t y_um;
    uint32_t z_um;
    uint32_t latency_us;
    uint32_t purposes;
    uint8_t input_binding; /* HID keyboard usage (page 0x07), 0 for none */
    uint16_t key_code;     /* device-specific key ID, never sent to the host */
} la_lamp;

typedef struct la_array {
    /* Fixed attributes, filled in before la_reset. */
    uint16_t lamp_count;
    uint32_t width_um;
    uint32_t height_um;
    uint32_t depth_um;
    uint32_t kind;
    uint32_t min_update_us;
    la_lamp lamps[LA_MAX_LAMPS];

    /* Runtime state. */
    uint16_t attr_cursor;          /* lamp reported by the next attributes response */
    bool autonomous;               /* true: the keyboard runs its own effects */
    la_color staged[LA_MAX_LAMPS]; /* colours received for the frame in progress */
    la_color frame[LA_MAX_LAMPS];  /* last complete frame */
} la_array;

typedef enum la_result {
    LA_RESULT_OK = 0,       /* report accepted, nothing for the caller to do */
    LA_RESULT_FRAME_READY,  /* a complete frame is in a->frame */
    LA_RESULT_MODE_CHANGED, /* a->autonomous changed */
    LA_RESULT_BAD_REPORT    /* unknown report ID or buffer too short */
} la_result;

extern const uint8_t la_report_descriptor[];
extern const size_t la_report_descriptor_len;

/* Clears the runtime state. A LampArray always starts in autonomous mode. */
void la_reset(la_array *a);

/*
 * Answers a GetFeature request. Writes the report, starting with its ID, into
 * buf and returns its length, or 0 for an unknown ID or a short buffer.
 */
size_t la_get_feature(la_array *a, uint8_t report_id, uint8_t *buf, size_t len);

/* Applies a SetFeature report. buf starts with the report ID. */
la_result la_set_feature(la_array *a, const uint8_t *buf, size_t len);

#ifdef __cplusplus
}
#endif

#endif /* LDL_LAMPARRAY_H */
