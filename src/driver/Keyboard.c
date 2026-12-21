/*
 * Access to the physical Spectrum keyboard. See Keyboard.h.
 */
#include "Keyboard.h"

#include <cfgmgr32.h>
#include <hidsdi.h>
#include <wchar.h>

VOID KeyboardInit(_Out_ PKEYBOARD Keyboard)
{
    Keyboard->Handle = INVALID_HANDLE_VALUE;
    ZeroMemory(Keyboard->Packet, sizeof(Keyboard->Packet));
}

static BOOL SetFeature(_Inout_ PKEYBOARD Keyboard)
{
    return HidD_SetFeature(Keyboard->Handle, Keyboard->Packet, SP_REPORT_LEN);
}

static BOOL GetFeature(_Inout_ PKEYBOARD Keyboard)
{
    ZeroMemory(Keyboard->Packet, sizeof(Keyboard->Packet));
    Keyboard->Packet[0] = SP_REPORT_ID;
    return HidD_GetFeature(Keyboard->Handle, Keyboard->Packet, SP_REPORT_LEN);
}

/* Sends the request already in Keyboard->Packet and reads the answer into it. */
static BOOL Transact(_Inout_ PKEYBOARD Keyboard)
{
    return SetFeature(Keyboard) && GetFeature(Keyboard);
}

/*
 * True if the interface at Path is a Spectrum keyboard collection: vendor
 * 048D with 960-byte feature reports, which is how Lenovo Legion Toolkit
 * recognises it. Opened without access rights, so keyboards and mice that
 * Windows holds exclusively can still be queried.
 */
static BOOL IsSpectrumCollection(_In_ PCWSTR Path)
{
    HANDLE handle;
    HIDD_ATTRIBUTES attributes;
    PHIDP_PREPARSED_DATA preparsed = NULL;
    HIDP_CAPS caps;
    BOOL match = FALSE;

    handle = CreateFileW(Path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL, OPEN_EXISTING, 0, NULL);
    if (handle == INVALID_HANDLE_VALUE) {
        return FALSE;
    }

    attributes.Size = sizeof(attributes);
    if (HidD_GetAttributes(handle, &attributes) && attributes.VendorID == SP_VENDOR_ID &&
        HidD_GetPreparsedData(handle, &preparsed)) {
        if (HidP_GetCaps(preparsed, &caps) == HIDP_STATUS_SUCCESS &&
            caps.FeatureReportByteLength == SP_REPORT_LEN) {
            match = TRUE;
        }
        HidD_FreePreparsedData(preparsed);
    }

    CloseHandle(handle);
    return match;
}

/* Opens Path for reading and writing, and checks the keyboard answers. */
static BOOL TryOpen(_Inout_ PKEYBOARD Keyboard, _In_ PCWSTR Path)
{
    Keyboard->Handle = CreateFileW(Path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                   NULL, OPEN_EXISTING, 0, NULL);
    if (Keyboard->Handle == INVALID_HANDLE_VALUE) {
        return FALSE;
    }

    sp_req_compatibility(Keyboard->Packet);
    if (Transact(Keyboard) && sp_resp_compatible(Keyboard->Packet)) {
        return TRUE;
    }

    KeyboardClose(Keyboard);
    return FALSE;
}

BOOL KeyboardOpen(_Inout_ PKEYBOARD Keyboard)
{
    GUID hidGuid;
    ULONG length = 0;
    PWSTR list = NULL;
    PWSTR path;
    CONFIGRET result = CR_BUFFER_SMALL;
    int attempt;
    BOOL opened = FALSE;

    KeyboardClose(Keyboard);
    HidD_GetHidGuid(&hidGuid);

    /* The list can grow between the two calls; retry a few times. */
    for (attempt = 0; attempt < 3 && result == CR_BUFFER_SMALL; attempt++) {
        if (list != NULL) {
            HeapFree(GetProcessHeap(), 0, list);
            list = NULL;
        }
        result = CM_Get_Device_Interface_List_SizeW(&length, &hidGuid, NULL,
                                                    CM_GET_DEVICE_INTERFACE_LIST_PRESENT);
        if (result != CR_SUCCESS || length <= 1) {
            return FALSE;
        }
        list = (PWSTR)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, length * sizeof(WCHAR));
        if (list == NULL) {
            return FALSE;
        }
        result = CM_Get_Device_Interface_ListW(&hidGuid, NULL, list, length,
                                               CM_GET_DEVICE_INTERFACE_LIST_PRESENT);
    }

    if (result == CR_SUCCESS) {
        for (path = list; *path != L'\0'; path += wcslen(path) + 1) {
            if (IsSpectrumCollection(path) && TryOpen(Keyboard, path)) {
                opened = TRUE;
                break;
            }
        }
    }

    if (list != NULL) {
        HeapFree(GetProcessHeap(), 0, list);
    }
    return opened;
}

VOID KeyboardClose(_Inout_ PKEYBOARD Keyboard)
{
    if (Keyboard->Handle != INVALID_HANDLE_VALUE) {
        CloseHandle(Keyboard->Handle);
        Keyboard->Handle = INVALID_HANDLE_VALUE;
    }
}

BOOL KeyboardReadKeyMap(_Inout_ PKEYBOARD Keyboard, _Out_ sp_keymap *KeyMap)
{
    UCHAR row;

    ZeroMemory(KeyMap, sizeof(*KeyMap));

    sp_req_key_count(Keyboard->Packet);
    if (!Transact(Keyboard) || !sp_resp_key_count(Keyboard->Packet, &KeyMap->rows, &KeyMap->cols)) {
        return FALSE;
    }

    for (row = 0; row < KeyMap->rows; row++) {
        sp_req_key_page(Keyboard->Packet, row, false);
        if (!Transact(Keyboard)) {
            return FALSE;
        }
        sp_resp_key_page(Keyboard->Packet, KeyMap->cols, KeyMap->codes[row]);
    }

    /* The extra page lists lamps outside the grid, such as the logo or vents. */
    sp_req_key_page(Keyboard->Packet, 0, true);
    if (Transact(Keyboard)) {
        sp_resp_key_page(Keyboard->Packet, KeyMap->cols, KeyMap->extra);
    }
    return TRUE;
}

BOOL KeyboardGetProfile(_Inout_ PKEYBOARD Keyboard, _Out_ UCHAR *Profile)
{
    *Profile = 0;
    sp_req_get_profile(Keyboard->Packet);
    if (!Transact(Keyboard)) {
        return FALSE;
    }
    *Profile = sp_resp_profile(Keyboard->Packet);
    return TRUE;
}

BOOL KeyboardAurora(_Inout_ PKEYBOARD Keyboard, _In_ BOOL Start, _In_ UCHAR Profile)
{
    sp_req_aurora(Keyboard->Packet, Start ? true : false, Profile);
    return SetFeature(Keyboard);
}

BOOL KeyboardShowProfile(_Inout_ PKEYBOARD Keyboard, _In_ UCHAR Profile)
{
    sp_req_set_profile(Keyboard->Packet, Profile);
    return SetFeature(Keyboard);
}

BOOL KeyboardSendFrame(_Inout_ PKEYBOARD Keyboard, _In_ const la_array *Lamps)
{
    sp_req_bitmap(Keyboard->Packet, Lamps);
    return SetFeature(Keyboard);
}
