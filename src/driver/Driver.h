/*
 * LegionDynamicLighting: a UMDF 2 HID minidriver that presents the Lenovo Legion
 * Spectrum keyboard to Windows as a HID LampArray, the device type Dynamic
 * Lighting controls.
 *
 * The HID side follows the pattern of Microsoft's vhidmini2 UMDF 2 sample:
 * mshidumdf.sys passes HID class requests to this driver as
 * IOCTL_UMDF_HID_* requests.
 */
#pragma once

#include <windows.h>
#include <wdf.h>
#include <hidport.h>

#include "Keyboard.h"
#include "lamparray.h"
#include "spectrum.h"

/*
 * IDs reported for the virtual device. 1209:0001 is the pid.codes test ID,
 * reserved for private, non-distributed devices.
 */
#define LDL_VENDOR_ID  0x1209
#define LDL_PRODUCT_ID 0x0001
#define LDL_VERSION    0x0001

#define LDL_MANUFACTURER_STRING L"LegionDynamicLighting"
#define LDL_PRODUCT_STRING      L"Legion Spectrum Keyboard (LampArray)"
#define LDL_SERIAL_STRING       L"0001"

/*
 * Default physical size of the lit area, in micrometres. A Legion 7 16"
 * keyboard deck with number pad is about 330 x 115 mm. Override per device
 * with the KeyboardWidthUm and KeyboardHeightUm registry values.
 */
#define LDL_DEFAULT_WIDTH_UM  330000u
#define LDL_DEFAULT_HEIGHT_UM 115000u
#define LDL_DEFAULT_DEPTH_UM  1000u

/*
 * Shortest time between two frames sent to the keyboard. Lenovo Legion
 * Toolkit refreshes Aurora every 60 ms; 33 ms is about 30 frames a second.
 */
#define LDL_UPDATE_INTERVAL_MS 33u

/* While the host controls the lights, the frame is re-sent this often. */
#define LDL_KEEPALIVE_MS 1000u

/* How often, while Aurora runs on a set profile, the keyboard is checked for a switch to another. */
#define LDL_PROFILE_CHECK_MS 1000u

/* The pause after switching profile before Aurora starts again, as Lenovo's software leaves. */
#define LDL_PROFILE_SWITCH_MS 100u

/* AuroraProfile registry value meaning "use the profile the keyboard shows". */
#define LDL_PROFILE_ACTIVE 0xFFFFFFFFu

typedef struct _DEVICE_CONTEXT {
    WDFDEVICE Device;
    WDFQUEUE ManualQueue;
    WDFWAITLOCK Lock;      /* guards everything below */
    WDFTIMER Timer;

    HID_DESCRIPTOR HidDescriptor;
    HID_DEVICE_ATTRIBUTES HidAttributes;

    KEYBOARD Keyboard;
    la_array Lamps;
    sp_geometry Geometry;
    ULONG ConfiguredProfile;
    UCHAR AuroraProfile;
    UCHAR ShownProfile;    /* the profile the keyboard showed before Aurora, to go back to (0 if none yet) */
    BOOLEAN RestoreProfile;
    BOOLEAN AuroraRunning;
    BOOLEAN FrameDirty;
    ULONGLONG LastSendMs;
    ULONGLONG LastProfileCheckMs;
} DEVICE_CONTEXT, *PDEVICE_CONTEXT;

WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(DEVICE_CONTEXT, GetDeviceContext);

DRIVER_INITIALIZE DriverEntry;
EVT_WDF_DRIVER_DEVICE_ADD EvtDeviceAdd;
EVT_WDF_DEVICE_PREPARE_HARDWARE EvtDevicePrepareHardware;
EVT_WDF_DEVICE_RELEASE_HARDWARE EvtDeviceReleaseHardware;
EVT_WDF_DEVICE_D0_EXIT EvtDeviceD0Exit;
EVT_WDF_IO_QUEUE_IO_DEVICE_CONTROL EvtIoDeviceControl;
EVT_WDF_TIMER EvtFrameTimer;
