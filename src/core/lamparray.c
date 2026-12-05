/*
 * HID LampArray device model. See lamparray.h.
 *
 * The report descriptor follows the layout of Microsoft's LampArray reference
 * descriptor (ArduinoHidForWindows, MIT licence; see THIRD_PARTY_NOTICES.md).
 */
#include "lamparray.h"

#include <string.h>

const uint8_t la_report_descriptor[] = {
    0x05, 0x59,                   /* Usage Page (Lighting and Illumination) */
    0x09, 0x01,                   /* Usage (LampArray) */
    0xA1, 0x01,                   /* Collection (Application) */

    0x85, LA_REPORT_ID_ARRAY_ATTRIBUTES,
    0x09, 0x02,                   /*   Usage (LampArrayAttributesReport) */
    0xA1, 0x02,                   /*   Collection (Logical) */
    0x09, 0x03,                   /*     Usage (LampCount) */
    0x15, 0x00,                   /*     Logical Minimum (0) */
    0x27, 0xFF, 0xFF, 0x00, 0x00, /*     Logical Maximum (65535) */
    0x95, 0x01,                   /*     Report Count (1) */
    0x75, 0x10,                   /*     Report Size (16) */
    0xB1, 0x03,                   /*     Feature (Const, Var, Abs) */
    0x09, 0x04,                   /*     Usage (BoundingBoxWidthInMicrometers) */
    0x09, 0x05,                   /*     Usage (BoundingBoxHeightInMicrometers) */
    0x09, 0x06,                   /*     Usage (BoundingBoxDepthInMicrometers) */
    0x09, 0x07,                   /*     Usage (LampArrayKind) */
    0x09, 0x08,                   /*     Usage (MinUpdateIntervalInMicroseconds) */
    0x27, 0xFF, 0xFF, 0xFF, 0x7F, /*     Logical Maximum (2147483647) */
    0x95, 0x05,                   /*     Report Count (5) */
    0x75, 0x20,                   /*     Report Size (32) */
    0xB1, 0x03,                   /*     Feature (Const, Var, Abs) */
    0xC0,                         /*   End Collection */

    0x85, LA_REPORT_ID_LAMP_ATTR_REQUEST,
    0x09, 0x20,                   /*   Usage (LampAttributesRequestReport) */
    0xA1, 0x02,                   /*   Collection (Logical) */
    0x09, 0x21,                   /*     Usage (LampId) */
    0x27, 0xFF, 0xFF, 0x00, 0x00, /*     Logical Maximum (65535) */
    0x95, 0x01,                   /*     Report Count (1) */
    0x75, 0x10,                   /*     Report Size (16) */
    0xB1, 0x02,                   /*     Feature (Data, Var, Abs) */
    0xC0,                         /*   End Collection */

    0x85, LA_REPORT_ID_LAMP_ATTR_RESPONSE,
    0x09, 0x22,                   /*   Usage (LampAttributesResponseReport) */
    0xA1, 0x02,                   /*   Collection (Logical) */
    0x09, 0x21,                   /*     Usage (LampId) */
    0xB1, 0x02,                   /*     Feature (Data, Var, Abs): 1 x 16 bits */
    0x09, 0x23,                   /*     Usage (PositionXInMicrometers) */
    0x09, 0x24,                   /*     Usage (PositionYInMicrometers) */
    0x09, 0x25,                   /*     Usage (PositionZInMicrometers) */
    0x09, 0x27,                   /*     Usage (UpdateLatencyInMicroseconds) */
    0x09, 0x26,                   /*     Usage (LampPurposes) */
    0x27, 0xFF, 0xFF, 0xFF, 0x7F, /*     Logical Maximum (2147483647) */
    0x95, 0x05,                   /*     Report Count (5) */
    0x75, 0x20,                   /*     Report Size (32) */
    0xB1, 0x02,                   /*     Feature (Data, Var, Abs) */
    0x09, 0x28,                   /*     Usage (RedLevelCount) */
    0x09, 0x29,                   /*     Usage (GreenLevelCount) */
    0x09, 0x2A,                   /*     Usage (BlueLevelCount) */
    0x09, 0x2B,                   /*     Usage (IntensityLevelCount) */
    0x09, 0x2C,                   /*     Usage (IsProgrammable) */
    0x09, 0x2D,                   /*     Usage (InputBinding) */
    0x26, 0xFF, 0x00,             /*     Logical Maximum (255) */
    0x95, 0x06,                   /*     Report Count (6) */
    0x75, 0x08,                   /*     Report Size (8) */
    0xB1, 0x02,                   /*     Feature (Data, Var, Abs) */
    0xC0,                         /*   End Collection */

    0x85, LA_REPORT_ID_MULTI_UPDATE,
    0x09, 0x50,                   /*   Usage (LampMultiUpdateReport) */
    0xA1, 0x02,                   /*   Collection (Logical) */
    0x09, 0x03,                   /*     Usage (LampCount) */
    0x25, 0x08,                   /*     Logical Maximum (8) */
    0x95, 0x01,                   /*     Report Count (1) */
    0xB1, 0x02,                   /*     Feature (Data, Var, Abs): 1 x 8 bits */
    0x09, 0x55,                   /*     Usage (LampUpdateFlags) */
    0x25, 0x01,                   /*     Logical Maximum (1) */
    0xB1, 0x02,                   /*     Feature (Data, Var, Abs): 1 x 8 bits */
    0x09, 0x21,                   /*     Usage (LampId) */
    0x27, 0xFF, 0xFF, 0x00, 0x00, /*     Logical Maximum (65535) */
    0x95, 0x08,                   /*     Report Count (8) */
    0x75, 0x10,                   /*     Report Size (16) */
    0xB1, 0x02,                   /*     Feature (Data, Var, Abs) */
    0x09, 0x51, 0x09, 0x52, 0x09, 0x53, 0x09, 0x54, /* Red, Green, Blue, Intensity x 8 */
    0x09, 0x51, 0x09, 0x52, 0x09, 0x53, 0x09, 0x54,
    0x09, 0x51, 0x09, 0x52, 0x09, 0x53, 0x09, 0x54,
    0x09, 0x51, 0x09, 0x52, 0x09, 0x53, 0x09, 0x54,
    0x09, 0x51, 0x09, 0x52, 0x09, 0x53, 0x09, 0x54,
    0x09, 0x51, 0x09, 0x52, 0x09, 0x53, 0x09, 0x54,
    0x09, 0x51, 0x09, 0x52, 0x09, 0x53, 0x09, 0x54,
    0x09, 0x51, 0x09, 0x52, 0x09, 0x53, 0x09, 0x54,
    0x26, 0xFF, 0x00,             /*     Logical Maximum (255) */
    0x95, 0x20,                   /*     Report Count (32) */
    0x75, 0x08,                   /*     Report Size (8) */
    0xB1, 0x02,                   /*     Feature (Data, Var, Abs) */
    0xC0,                         /*   End Collection */

    0x85, LA_REPORT_ID_RANGE_UPDATE,
    0x09, 0x60,                   /*   Usage (LampRangeUpdateReport) */
    0xA1, 0x02,                   /*   Collection (Logical) */
    0x09, 0x55,                   /*     Usage (LampUpdateFlags) */
    0x25, 0x01,                   /*     Logical Maximum (1) */
    0x95, 0x01,                   /*     Report Count (1) */
    0xB1, 0x02,                   /*     Feature (Data, Var, Abs): 1 x 8 bits */
    0x09, 0x61,                   /*     Usage (LampIdStart) */
    0x09, 0x62,                   /*     Usage (LampIdEnd) */
    0x27, 0xFF, 0xFF, 0x00, 0x00, /*     Logical Maximum (65535) */
    0x95, 0x02,                   /*     Report Count (2) */
    0x75, 0x10,                   /*     Report Size (16) */
    0xB1, 0x02,                   /*     Feature (Data, Var, Abs) */
    0x09, 0x51, 0x09, 0x52, 0x09, 0x53, 0x09, 0x54, /* Red, Green, Blue, Intensity */
    0x26, 0xFF, 0x00,             /*     Logical Maximum (255) */
    0x95, 0x04,                   /*     Report Count (4) */
    0x75, 0x08,                   /*     Report Size (8) */
    0xB1, 0x02,                   /*     Feature (Data, Var, Abs) */
    0xC0,                         /*   End Collection */

    0x85, LA_REPORT_ID_CONTROL,
    0x09, 0x70,                   /*   Usage (LampArrayControlReport) */
    0xA1, 0x02,                   /*   Collection (Logical) */
    0x09, 0x71,                   /*     Usage (AutonomousMode) */
    0x25, 0x01,                   /*     Logical Maximum (1) */
    0x95, 0x01,                   /*     Report Count (1) */
    0xB1, 0x02,                   /*     Feature (Data, Var, Abs): 1 x 8 bits */
    0xC0,                         /*   End Collection */

    0xC0                          /* End Collection */
};

const size_t la_report_descriptor_len = sizeof(la_report_descriptor);

static void put16(uint8_t *p, uint16_t v)
{
    p[0] = (uint8_t)(v & 0xFFu);
    p[1] = (uint8_t)(v >> 8);
}

static void put32(uint8_t *p, uint32_t v)
{
    p[0] = (uint8_t)(v & 0xFFu);
    p[1] = (uint8_t)((v >> 8) & 0xFFu);
    p[2] = (uint8_t)((v >> 16) & 0xFFu);
    p[3] = (uint8_t)(v >> 24);
}

static uint16_t get16(const uint8_t *p)
{
    return (uint16_t)(p[0] | (p[1] << 8));
}

void la_reset(la_array *a)
{
    a->attr_cursor = 0;
    a->autonomous = true;
    memset(a->staged, 0, sizeof(a->staged));
    memset(a->frame, 0, sizeof(a->frame));
}

static size_t write_array_attributes(const la_array *a, uint8_t *buf)
{
    buf[0] = LA_REPORT_ID_ARRAY_ATTRIBUTES;
    put16(buf + 1, a->lamp_count);
    put32(buf + 3, a->width_um);
    put32(buf + 7, a->height_um);
    put32(buf + 11, a->depth_um);
    put32(buf + 15, a->kind);
    put32(buf + 19, a->min_update_us);
    return LA_ARRAY_ATTRIBUTES_LEN;
}

static size_t write_lamp_attributes(la_array *a, uint8_t *buf)
{
    uint16_t id = a->attr_cursor;
    const la_lamp *lamp = &a->lamps[id];

    buf[0] = LA_REPORT_ID_LAMP_ATTR_RESPONSE;
    put16(buf + 1, id);
    put32(buf + 3, lamp->x_um);
    put32(buf + 7, lamp->y_um);
    put32(buf + 11, lamp->z_um);
    put32(buf + 15, lamp->latency_us);
    put32(buf + 19, lamp->purposes);
    buf[23] = 0xFF; /* RedLevelCount */
    buf[24] = 0xFF; /* GreenLevelCount */
    buf[25] = 0xFF; /* BlueLevelCount */
    buf[26] = 0x01; /* IntensityLevelCount: on or off only */
    buf[27] = 0x01; /* IsProgrammable */
    buf[28] = lamp->input_binding;

    /* The host walks the lamps in order; wrap to 0 after the last one. */
    a->attr_cursor = (uint16_t)((id + 1u < a->lamp_count) ? id + 1u : 0u);
    return LA_LAMP_ATTR_RESPONSE_LEN;
}

size_t la_get_feature(la_array *a, uint8_t report_id, uint8_t *buf, size_t len)
{
    switch (report_id) {
    case LA_REPORT_ID_ARRAY_ATTRIBUTES:
        if (len < LA_ARRAY_ATTRIBUTES_LEN) {
            return 0;
        }
        return write_array_attributes(a, buf);
    case LA_REPORT_ID_LAMP_ATTR_RESPONSE:
        if (len < LA_LAMP_ATTR_RESPONSE_LEN || a->lamp_count == 0) {
            return 0;
        }
        return write_lamp_attributes(a, buf);
    default:
        return 0;
    }
}

static la_color read_color(const uint8_t *p)
{
    la_color c;
    c.r = p[0];
    c.g = p[1];
    c.b = p[2];
    c.i = p[3];
    return c;
}

static la_result finish_update(la_array *a, uint8_t flags)
{
    if ((flags & LA_UPDATE_COMPLETE) == 0) {
        return LA_RESULT_OK;
    }
    memcpy(a->frame, a->staged, sizeof(a->frame));
    return LA_RESULT_FRAME_READY;
}

static la_result apply_multi_update(la_array *a, const uint8_t *buf)
{
    uint8_t count = buf[1];
    uint8_t flags = buf[2];
    uint8_t n;

    if (count > LA_MULTI_UPDATE_MAX) {
        return LA_RESULT_BAD_REPORT;
    }
    for (n = 0; n < count; n++) {
        uint16_t id = get16(buf + 3 + 2u * n);
        /* Ignore lamps outside the array, as the reference device does. */
        if (id < a->lamp_count) {
            a->staged[id] = read_color(buf + 3 + 2u * LA_MULTI_UPDATE_MAX + 4u * n);
        }
    }
    return finish_update(a, flags);
}

static la_result apply_range_update(la_array *a, const uint8_t *buf)
{
    uint8_t flags = buf[1];
    uint16_t start = get16(buf + 2);
    uint16_t end = get16(buf + 4);
    la_color color = read_color(buf + 6);
    uint32_t id;

    if (start > end || end >= a->lamp_count) {
        return LA_RESULT_BAD_REPORT;
    }
    for (id = start; id <= end; id++) {
        a->staged[id] = color;
    }
    return finish_update(a, flags);
}

la_result la_set_feature(la_array *a, const uint8_t *buf, size_t len)
{
    if (len < 1) {
        return LA_RESULT_BAD_REPORT;
    }

    switch (buf[0]) {
    case LA_REPORT_ID_LAMP_ATTR_REQUEST: {
        uint16_t id;
        if (len < LA_LAMP_ATTR_REQUEST_LEN) {
            return LA_RESULT_BAD_REPORT;
        }
        id = get16(buf + 1);
        /* The spec says an out-of-range LampId selects lamp 0. */
        a->attr_cursor = (uint16_t)((id < a->lamp_count) ? id : 0u);
        return LA_RESULT_OK;
    }
    case LA_REPORT_ID_MULTI_UPDATE:
        if (len < LA_MULTI_UPDATE_LEN) {
            return LA_RESULT_BAD_REPORT;
        }
        return apply_multi_update(a, buf);
    case LA_REPORT_ID_RANGE_UPDATE:
        if (len < LA_RANGE_UPDATE_LEN) {
            return LA_RESULT_BAD_REPORT;
        }
        return apply_range_update(a, buf);
    case LA_REPORT_ID_CONTROL: {
        bool autonomous;
        if (len < LA_CONTROL_LEN) {
            return LA_RESULT_BAD_REPORT;
        }
        autonomous = buf[1] != 0;
        if (autonomous == a->autonomous) {
            return LA_RESULT_OK;
        }
        a->autonomous = autonomous;
        return LA_RESULT_MODE_CHANGED;
    }
    default:
        return LA_RESULT_BAD_REPORT;
    }
}
