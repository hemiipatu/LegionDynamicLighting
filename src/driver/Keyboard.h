/*
 * Access to the physical Spectrum keyboard through its vendor HID collection,
 * using the Win32 HID API (HidD_*), the same way Lenovo Legion Toolkit does.
 *
 * Kept apart from the WDF code so that hidsdi.h and hidport.h are never
 * included in the same file.
 */
#pragma once

#include <windows.h>

#include "lamparray.h"
#include "spectrum.h"

typedef struct _KEYBOARD {
    HANDLE Handle;                 /* INVALID_HANDLE_VALUE when closed */
    UCHAR Packet[SP_REPORT_LEN];   /* scratch buffer for one feature report */
} KEYBOARD, *PKEYBOARD;

/* Marks the keyboard closed. Call once before anything else. */
VOID KeyboardInit(_Out_ PKEYBOARD Keyboard);

/* Finds the Spectrum keyboard, checks it answers the protocol, and opens it. */
BOOL KeyboardOpen(_Inout_ PKEYBOARD Keyboard);

VOID KeyboardClose(_Inout_ PKEYBOARD Keyboard);

/* Reads the key grid and the extra lamps. */
BOOL KeyboardReadKeyMap(_Inout_ PKEYBOARD Keyboard, _Out_ sp_keymap *KeyMap);

/* Reads the lighting profile the keyboard is showing (1 to 6 on Lenovo's software). */
BOOL KeyboardGetProfile(_Inout_ PKEYBOARD Keyboard, _Out_ UCHAR *Profile);

/* Starts or stops Aurora mode, in which the keyboard shows colours it is sent. */
BOOL KeyboardAurora(_Inout_ PKEYBOARD Keyboard, _In_ BOOL Start, _In_ UCHAR Profile);

/* Switches the keyboard to one of its stored profiles, by asking for that profile's effects. */
BOOL KeyboardShowProfile(_Inout_ PKEYBOARD Keyboard, _In_ UCHAR Profile);

/* Sends the last complete LampArray frame as one Aurora bitmap. */
BOOL KeyboardSendFrame(_Inout_ PKEYBOARD Keyboard, _In_ const la_array *Lamps);
