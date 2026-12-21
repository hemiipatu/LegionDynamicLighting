/*
 * LegionDynamicLighting UMDF 2 HID minidriver. See Driver.h.
 *
 * Flow:
 *   PrepareHardware  opens the Spectrum keyboard and builds the lamp table
 *                    from its key map.
 *   GetFeature       answers Windows' LampArray attribute queries.
 *   SetFeature       takes colour updates. When Windows turns autonomous mode
 *                    off, the keyboard is put in Aurora mode and each complete
 *                    frame is sent to it, at most every LDL_UPDATE_INTERVAL_MS.
 *                    Turning autonomous mode back on ends Aurora mode, so the
 *                    keyboard returns to its own lighting profile.
 */
#include "Driver.h"

#include <wchar.h>

/* ------------------------------------------------------------------------ */
/* Driver and device setup                                                  */
/* ------------------------------------------------------------------------ */

NTSTATUS DriverEntry(_In_ PDRIVER_OBJECT DriverObject, _In_ PUNICODE_STRING RegistryPath)
{
    WDF_DRIVER_CONFIG config;

    WDF_DRIVER_CONFIG_INIT(&config, EvtDeviceAdd);
    return WdfDriverCreate(DriverObject, RegistryPath, WDF_NO_OBJECT_ATTRIBUTES, &config, WDF_NO_HANDLE);
}

NTSTATUS EvtDeviceAdd(_In_ WDFDRIVER Driver, _Inout_ PWDFDEVICE_INIT DeviceInit)
{
    NTSTATUS status;
    WDF_PNPPOWER_EVENT_CALLBACKS pnpPower;
    WDF_OBJECT_ATTRIBUTES attributes;
    WDF_IO_QUEUE_CONFIG queueConfig;
    WDF_TIMER_CONFIG timerConfig;
    WDFDEVICE device;
    WDFQUEUE queue;
    PDEVICE_CONTEXT context;

    UNREFERENCED_PARAMETER(Driver);

    /* mshidumdf.sys is the function driver; this driver sits under it. */
    WdfFdoInitSetFilter(DeviceInit);

    WDF_PNPPOWER_EVENT_CALLBACKS_INIT(&pnpPower);
    pnpPower.EvtDevicePrepareHardware = EvtDevicePrepareHardware;
    pnpPower.EvtDeviceReleaseHardware = EvtDeviceReleaseHardware;
    pnpPower.EvtDeviceD0Exit = EvtDeviceD0Exit;
    WdfDeviceInitSetPnpPowerEventCallbacks(DeviceInit, &pnpPower);

    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attributes, DEVICE_CONTEXT);
    status = WdfDeviceCreate(&DeviceInit, &attributes, &device);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    context = GetDeviceContext(device);
    context->Device = device;
    KeyboardInit(&context->Keyboard);
    context->ConfiguredProfile = LDL_PROFILE_ACTIVE;

    context->HidAttributes.Size = (ULONG)sizeof(HID_DEVICE_ATTRIBUTES);
    context->HidAttributes.VendorID = LDL_VENDOR_ID;
    context->HidAttributes.ProductID = LDL_PRODUCT_ID;
    context->HidAttributes.VersionNumber = LDL_VERSION;

    context->HidDescriptor.bLength = (UCHAR)sizeof(HID_DESCRIPTOR);
    context->HidDescriptor.bDescriptorType = 0x21;  /* HID */
    context->HidDescriptor.bcdHID = 0x0111;
    context->HidDescriptor.bCountry = 0;
    context->HidDescriptor.bNumDescriptors = 1;
    context->HidDescriptor.DescriptorList[0].bReportType = 0x22;  /* report descriptor */
    context->HidDescriptor.DescriptorList[0].wReportLength = (USHORT)la_report_descriptor_len;

    WDF_OBJECT_ATTRIBUTES_INIT(&attributes);
    attributes.ParentObject = device;
    status = WdfWaitLockCreate(&attributes, &context->Lock);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    WDF_TIMER_CONFIG_INIT(&timerConfig, EvtFrameTimer);
    timerConfig.AutomaticSerialization = FALSE;  /* the wait lock serialises instead */
    WDF_OBJECT_ATTRIBUTES_INIT(&attributes);
    attributes.ParentObject = device;
    status = WdfTimerCreate(&timerConfig, &attributes, &context->Timer);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    /* Requests from mshidumdf.sys, one at a time. */
    WDF_IO_QUEUE_CONFIG_INIT_DEFAULT_QUEUE(&queueConfig, WdfIoQueueDispatchSequential);
    queueConfig.EvtIoDeviceControl = EvtIoDeviceControl;
    status = WdfIoQueueCreate(device, &queueConfig, WDF_NO_OBJECT_ATTRIBUTES, &queue);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    /*
     * The LampArray has no input reports, so read requests are parked here and
     * only completed (cancelled) when the device goes away.
     */
    WDF_IO_QUEUE_CONFIG_INIT(&queueConfig, WdfIoQueueDispatchManual);
    return WdfIoQueueCreate(device, &queueConfig, WDF_NO_OBJECT_ATTRIBUTES, &context->ManualQueue);
}

/* Reads a size in micrometres, accepting 1 cm to 1 m; anything else keeps Size as it is. */
static VOID ReadMicrometres(_In_ WDFKEY Key, _In_ PCWSTR Name, _Inout_ uint32_t *Size)
{
    UNICODE_STRING name;
    ULONG value;

    RtlInitUnicodeString(&name, Name);
    if (NT_SUCCESS(WdfRegistryQueryULong(Key, &name, &value)) && value >= 10000 && value <= 1000000) {
        *Size = value;
    }
}

/* Reads optional overrides from the device's hardware registry key. */
static VOID ReadSettings(_Inout_ PDEVICE_CONTEXT Context)
{
    WDFKEY key;
    UNICODE_STRING name;
    ULONG value;

    Context->ConfiguredProfile = LDL_PROFILE_ACTIVE;
    Context->Geometry.width_um = LDL_DEFAULT_WIDTH_UM;
    Context->Geometry.height_um = LDL_DEFAULT_HEIGHT_UM;
    Context->Geometry.depth_um = LDL_DEFAULT_DEPTH_UM;
    Context->Geometry.update_interval_us = LDL_UPDATE_INTERVAL_MS * 1000u;

    if (!NT_SUCCESS(WdfDeviceOpenRegistryKey(Context->Device, PLUGPLAY_REGKEY_DEVICE, KEY_READ,
                                             WDF_NO_OBJECT_ATTRIBUTES, &key))) {
        return;
    }

    /* Only a profile the keyboard has; anything else uses the one showing. */
    RtlInitUnicodeString(&name, L"AuroraProfile");
    if (NT_SUCCESS(WdfRegistryQueryULong(key, &name, &value)) && SP_IS_PROFILE(value)) {
        Context->ConfiguredProfile = value;
    }
    ReadMicrometres(key, L"KeyboardWidthUm", &Context->Geometry.width_um);
    ReadMicrometres(key, L"KeyboardHeightUm", &Context->Geometry.height_um);

    WdfRegistryClose(key);
}

/* ------------------------------------------------------------------------ */
/* Keyboard control. Callers hold Context->Lock.                            */
/* ------------------------------------------------------------------------ */

static VOID StartAurora(_Inout_ PDEVICE_CONTEXT Context)
{
    UCHAR profile;

    if (Context->AuroraRunning || Context->Keyboard.Handle == INVALID_HANDLE_VALUE) {
        return;
    }
    if (Context->ConfiguredProfile != LDL_PROFILE_ACTIVE) {
        UCHAR showing;

        profile = (UCHAR)Context->ConfiguredProfile;
        /*
         * Aurora on a set profile leaves the keyboard on it afterwards, so the one it was
         * showing is noted and switched back to when Windows hands the lighting back. If the
         * keyboard is already on the set profile (it was not handed back last time), the one
         * noted before is kept.
         */
        if (KeyboardGetProfile(&Context->Keyboard, &showing) && showing != profile && SP_IS_PROFILE(showing)) {
            Context->ShownProfile = showing;
        }
        Context->RestoreProfile = (BOOLEAN)(SP_IS_PROFILE(Context->ShownProfile) && Context->ShownProfile != profile);
    } else if (!KeyboardGetProfile(&Context->Keyboard, &profile)) {
        return;
    }
    if (KeyboardAurora(&Context->Keyboard, TRUE, profile)) {
        Context->AuroraProfile = profile;
        Context->AuroraRunning = TRUE;
        Context->LastSendMs = 0;
    }
}

static VOID StopAurora(_Inout_ PDEVICE_CONTEXT Context)
{
    if (!Context->AuroraRunning) {
        return;
    }
    WdfTimerStop(Context->Timer, FALSE);
    if (Context->Keyboard.Handle != INVALID_HANDLE_VALUE) {
        KeyboardAurora(&Context->Keyboard, FALSE, Context->AuroraProfile);
        if (Context->RestoreProfile) {
            KeyboardShowProfile(&Context->Keyboard, Context->ShownProfile);
        }
    }
    Context->AuroraRunning = FALSE;
    Context->FrameDirty = FALSE;
}

/*
 * With a set profile, keeps the keyboard on it: the keyboard's own profile key still switches
 * profiles while Windows lights it, and that profile's lighting would then show through. The one
 * chosen is noted, to switch to when Windows hands the lighting back.
 */
static VOID KeepAuroraProfile(_Inout_ PDEVICE_CONTEXT Context)
{
    UCHAR showing;
    ULONGLONG now = GetTickCount64();

    if (Context->ConfiguredProfile == LDL_PROFILE_ACTIVE || now - Context->LastProfileCheckMs < LDL_PROFILE_CHECK_MS) {
        return;
    }
    Context->LastProfileCheckMs = now;
    if (KeyboardGetProfile(&Context->Keyboard, &showing) && showing != Context->AuroraProfile && SP_IS_PROFILE(showing)) {
        Context->ShownProfile = showing;
        Context->RestoreProfile = TRUE;
        /* As Lenovo's software changes profile: stop Aurora, switch, give the keyboard a moment, start again. */
        KeyboardAurora(&Context->Keyboard, FALSE, showing);
        KeyboardShowProfile(&Context->Keyboard, Context->AuroraProfile);
        Sleep(LDL_PROFILE_SWITCH_MS);
        KeyboardAurora(&Context->Keyboard, TRUE, Context->AuroraProfile);
    }
}

/* Sends the current frame and arms the keep-alive. */
static VOID SendFrame(_Inout_ PDEVICE_CONTEXT Context)
{
    if (!Context->AuroraRunning || Context->Keyboard.Handle == INVALID_HANDLE_VALUE) {
        return;
    }
    KeepAuroraProfile(Context);
    KeyboardSendFrame(&Context->Keyboard, &Context->Lamps);
    Context->FrameDirty = FALSE;
    Context->LastSendMs = GetTickCount64();
    WdfTimerStart(Context->Timer, WDF_REL_TIMEOUT_IN_MS(LDL_KEEPALIVE_MS));
}

/* Sends a new frame now, or when the update interval allows. */
static VOID QueueFrame(_Inout_ PDEVICE_CONTEXT Context)
{
    ULONGLONG elapsed;

    StartAurora(Context);
    if (!Context->AuroraRunning) {
        return;
    }
    elapsed = GetTickCount64() - Context->LastSendMs;
    if (elapsed >= LDL_UPDATE_INTERVAL_MS) {
        SendFrame(Context);
        return;
    }
    Context->FrameDirty = TRUE;
    WdfTimerStart(Context->Timer, WDF_REL_TIMEOUT_IN_MS(LDL_UPDATE_INTERVAL_MS - elapsed));
}

VOID EvtFrameTimer(_In_ WDFTIMER Timer)
{
    PDEVICE_CONTEXT context = GetDeviceContext((WDFDEVICE)WdfTimerGetParentObject(Timer));

    /* Either a delayed frame is due or the keep-alive fired: send it either way. */
    WdfWaitLockAcquire(context->Lock, NULL);
    SendFrame(context);
    WdfWaitLockRelease(context->Lock);
}

/* ------------------------------------------------------------------------ */
/* PnP and power                                                            */
/* ------------------------------------------------------------------------ */

NTSTATUS EvtDevicePrepareHardware(_In_ WDFDEVICE Device, _In_ WDFCMRESLIST ResourcesRaw,
                                  _In_ WDFCMRESLIST ResourcesTranslated)
{
    PDEVICE_CONTEXT context = GetDeviceContext(Device);
    sp_keymap keyMap;
    NTSTATUS status = STATUS_SUCCESS;

    UNREFERENCED_PARAMETER(ResourcesRaw);
    UNREFERENCED_PARAMETER(ResourcesTranslated);

    ReadSettings(context);

    WdfWaitLockAcquire(context->Lock, NULL);
    if (!KeyboardOpen(&context->Keyboard)) {
        status = STATUS_DEVICE_NOT_CONNECTED;
    } else if (!KeyboardReadKeyMap(&context->Keyboard, &keyMap) ||
               sp_build_lamps(&keyMap, &context->Geometry, &context->Lamps) == 0) {
        KeyboardClose(&context->Keyboard);
        status = STATUS_DEVICE_DATA_ERROR;
    } else {
        la_reset(&context->Lamps);
        context->AuroraRunning = FALSE;
        context->FrameDirty = FALSE;
    }
    WdfWaitLockRelease(context->Lock);

    return status;
}

NTSTATUS EvtDeviceReleaseHardware(_In_ WDFDEVICE Device, _In_ WDFCMRESLIST ResourcesTranslated)
{
    PDEVICE_CONTEXT context = GetDeviceContext(Device);

    UNREFERENCED_PARAMETER(ResourcesTranslated);

    WdfTimerStop(context->Timer, TRUE);
    WdfWaitLockAcquire(context->Lock, NULL);
    StopAurora(context);
    KeyboardClose(&context->Keyboard);
    WdfWaitLockRelease(context->Lock);

    return STATUS_SUCCESS;
}

NTSTATUS EvtDeviceD0Exit(_In_ WDFDEVICE Device, _In_ WDF_POWER_DEVICE_STATE TargetState)
{
    PDEVICE_CONTEXT context = GetDeviceContext(Device);

    UNREFERENCED_PARAMETER(TargetState);

    /* Hand the keyboard back to its own lighting before sleep or removal. */
    WdfTimerStop(context->Timer, TRUE);
    WdfWaitLockAcquire(context->Lock, NULL);
    StopAurora(context);
    la_reset(&context->Lamps);
    WdfWaitLockRelease(context->Lock);

    return STATUS_SUCCESS;
}

/* ------------------------------------------------------------------------ */
/* HID requests                                                             */
/* ------------------------------------------------------------------------ */

static NTSTATUS CopyToRequest(_In_ WDFREQUEST Request, _In_reads_bytes_(Length) const VOID *Source,
                              _In_ size_t Length)
{
    NTSTATUS status;
    WDFMEMORY memory;
    size_t outputLength;

    status = WdfRequestRetrieveOutputMemory(Request, &memory);
    if (!NT_SUCCESS(status)) {
        return status;
    }
    WdfMemoryGetBuffer(memory, &outputLength);
    if (outputLength < Length) {
        return STATUS_INVALID_BUFFER_SIZE;
    }
    status = WdfMemoryCopyFromBuffer(memory, 0, (PVOID)Source, Length);
    if (NT_SUCCESS(status)) {
        WdfRequestSetInformation(Request, Length);
    }
    return status;
}

/*
 * mshidumdf.sys splits HID_XFER_PACKET into two buffers. For reads from the
 * device the report ID is in the input buffer and the report goes in the
 * output buffer.
 */
static NTSTATUS GetReadPacket(_In_ WDFREQUEST Request, _Out_ HID_XFER_PACKET *Packet)
{
    NTSTATUS status;
    WDFMEMORY memory;
    size_t length;
    PVOID buffer;

    RtlZeroMemory(Packet, sizeof(*Packet));
    status = WdfRequestRetrieveInputMemory(Request, &memory);
    if (!NT_SUCCESS(status)) {
        return status;
    }
    buffer = WdfMemoryGetBuffer(memory, &length);
    if (length < sizeof(UCHAR)) {
        return STATUS_INVALID_BUFFER_SIZE;
    }
    Packet->reportId = *(PUCHAR)buffer;

    status = WdfRequestRetrieveOutputMemory(Request, &memory);
    if (!NT_SUCCESS(status)) {
        return status;
    }
    Packet->reportBuffer = (PUCHAR)WdfMemoryGetBuffer(memory, &length);
    Packet->reportBufferLen = (ULONG)length;
    return STATUS_SUCCESS;
}

/*
 * For writes to the device the report is in the input buffer, and the report
 * ID is passed as the output buffer's length (the output buffer itself cannot
 * be read).
 */
static NTSTATUS GetWritePacket(_In_ WDFREQUEST Request, _Out_ HID_XFER_PACKET *Packet)
{
    NTSTATUS status;
    WDFMEMORY memory;
    size_t length;

    RtlZeroMemory(Packet, sizeof(*Packet));
    status = WdfRequestRetrieveOutputMemory(Request, &memory);
    if (!NT_SUCCESS(status)) {
        return status;
    }
    WdfMemoryGetBuffer(memory, &length);
    Packet->reportId = (UCHAR)length;

    status = WdfRequestRetrieveInputMemory(Request, &memory);
    if (!NT_SUCCESS(status)) {
        return status;
    }
    Packet->reportBuffer = (PUCHAR)WdfMemoryGetBuffer(memory, &length);
    Packet->reportBufferLen = (ULONG)length;
    return STATUS_SUCCESS;
}

static NTSTATUS HandleGetFeature(_In_ PDEVICE_CONTEXT Context, _In_ WDFREQUEST Request)
{
    NTSTATUS status;
    HID_XFER_PACKET packet;
    size_t written;

    status = GetReadPacket(Request, &packet);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    WdfWaitLockAcquire(Context->Lock, NULL);
    written = la_get_feature(&Context->Lamps, packet.reportId, packet.reportBuffer, packet.reportBufferLen);
    WdfWaitLockRelease(Context->Lock);

    if (written == 0) {
        return STATUS_INVALID_PARAMETER;
    }
    WdfRequestSetInformation(Request, written);
    return STATUS_SUCCESS;
}

static NTSTATUS HandleSetFeature(_In_ PDEVICE_CONTEXT Context, _In_ WDFREQUEST Request)
{
    NTSTATUS status;
    HID_XFER_PACKET packet;
    la_result result;

    status = GetWritePacket(Request, &packet);
    if (!NT_SUCCESS(status)) {
        return status;
    }
    /* The report starts with its ID; refuse anything that does not. */
    if (packet.reportBufferLen == 0 || packet.reportBuffer[0] != packet.reportId) {
        return STATUS_INVALID_PARAMETER;
    }

    WdfWaitLockAcquire(Context->Lock, NULL);
    result = la_set_feature(&Context->Lamps, packet.reportBuffer, packet.reportBufferLen);
    switch (result) {
    case LA_RESULT_MODE_CHANGED:
        if (Context->Lamps.autonomous) {
            StopAurora(Context);
        } else {
            StartAurora(Context);
        }
        break;
    case LA_RESULT_FRAME_READY:
        if (!Context->Lamps.autonomous) {
            QueueFrame(Context);
        }
        break;
    case LA_RESULT_BAD_REPORT:
        status = STATUS_INVALID_PARAMETER;
        break;
    default:
        break;
    }
    WdfWaitLockRelease(Context->Lock);

    if (NT_SUCCESS(status)) {
        WdfRequestSetInformation(Request, packet.reportBufferLen);
    }
    return status;
}

static NTSTATUS HandleGetString(_In_ WDFREQUEST Request)
{
    NTSTATUS status;
    WDFMEMORY memory;
    size_t length;
    PVOID buffer;
    PCWSTR string;

    status = WdfRequestRetrieveInputMemory(Request, &memory);
    if (!NT_SUCCESS(status)) {
        return status;
    }
    buffer = WdfMemoryGetBuffer(memory, &length);
    if (length < sizeof(ULONG)) {
        return STATUS_INVALID_BUFFER_SIZE;
    }

    /* Low word: string ID. High word: language ID, ignored. */
    switch (*(PULONG)buffer & 0xFFFF) {
    case HID_STRING_ID_IMANUFACTURER:
        string = LDL_MANUFACTURER_STRING;
        break;
    case HID_STRING_ID_IPRODUCT:
        string = LDL_PRODUCT_STRING;
        break;
    case HID_STRING_ID_ISERIALNUMBER:
        string = LDL_SERIAL_STRING;
        break;
    default:
        return STATUS_INVALID_PARAMETER;
    }
    return CopyToRequest(Request, string, (wcslen(string) + 1) * sizeof(WCHAR));
}

VOID EvtIoDeviceControl(_In_ WDFQUEUE Queue, _In_ WDFREQUEST Request, _In_ size_t OutputBufferLength,
                        _In_ size_t InputBufferLength, _In_ ULONG IoControlCode)
{
    PDEVICE_CONTEXT context = GetDeviceContext(WdfIoQueueGetDevice(Queue));
    NTSTATUS status;

    UNREFERENCED_PARAMETER(OutputBufferLength);
    UNREFERENCED_PARAMETER(InputBufferLength);

    switch (IoControlCode) {
    case IOCTL_HID_GET_DEVICE_DESCRIPTOR:
        status = CopyToRequest(Request, &context->HidDescriptor, context->HidDescriptor.bLength);
        break;
    case IOCTL_HID_GET_DEVICE_ATTRIBUTES:
        status = CopyToRequest(Request, &context->HidAttributes, sizeof(context->HidAttributes));
        break;
    case IOCTL_HID_GET_REPORT_DESCRIPTOR:
        status = CopyToRequest(Request, la_report_descriptor, la_report_descriptor_len);
        break;
    case IOCTL_HID_READ_REPORT:
        status = WdfRequestForwardToIoQueue(Request, context->ManualQueue);
        if (NT_SUCCESS(status)) {
            return; /* completed later, from the manual queue */
        }
        break;
    case IOCTL_UMDF_HID_GET_FEATURE:
        status = HandleGetFeature(context, Request);
        break;
    case IOCTL_UMDF_HID_SET_FEATURE:
        status = HandleSetFeature(context, Request);
        break;
    case IOCTL_HID_GET_STRING:
        status = HandleGetString(Request);
        break;
    case IOCTL_HID_WRITE_REPORT:
    case IOCTL_UMDF_HID_SET_OUTPUT_REPORT:
    case IOCTL_UMDF_HID_GET_INPUT_REPORT:
    case IOCTL_HID_GET_INDEXED_STRING:
    case IOCTL_HID_SEND_IDLE_NOTIFICATION_REQUEST:
    case IOCTL_HID_ACTIVATE_DEVICE:
    case IOCTL_HID_DEACTIVATE_DEVICE:
    case IOCTL_GET_PHYSICAL_DESCRIPTOR:
    default:
        status = STATUS_NOT_IMPLEMENTED;
        break;
    }

    WdfRequestComplete(Request, status);
}
