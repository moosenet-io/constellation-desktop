# Tartarus Pro (1532:0244) protocol notes — from Synapse 4 "Cherylene_MW" web bundle (products/580/mw), 2026-12-06

Transport: 91-byte feature report on HID MI_02 (open with CreateFile access 0). Packet = [reportId 0][status][tid][rem hi][rem lo][proto 0][size][class][id][args...][crc xor bytes 3..88][0].
Synapse lighting traffic uses tid 0x0C; queries answer on tid 1F/3F/FF too.

Command table: razer-cmds.txt (description strings are the GET names; GET id = SET id | 0x80).
Key ones:
- 00/04 set device mode [mode, 0] (00 normal, 03 driver). 00/84 get.
- 0F/03 custom frame [0, 0, row, startCol, endCol, RGB...] then 0F/02 apply custom [0,0,08] — what RzDeviceManager streams for Chroma.
- 02/36 set active keymap [profileId, keymapId]; 02/37 set target OBM keymap [keymapId]; 02/B7 get target OBM keymap.
- 02/0D Set Single Key Assignment (80 bytes): [profileId, buttonId(fwID), buttonMode(0 normal/1 hypershift), fnId, fnDataSize, fnData...]
- 02/12 Set Single Analog Key Assignment: [profileId, buttonId, mode, thresholdL, thresholdH, fnId, fnDataSize, fnData...]
- 02/19 Set Multi Analog Key Actuation Point, 02/1A rapid trigger.
- 02/33 add keymap, 02/34 remove keymap, 02/35 keymap name.
fnId: 0 off, 1 mouse button, 2 key (data [modifierMask, HIDusage], size 2), 3/4/5/15 macro types, 6 DPI, 7 profile, 9 power, 10 media, 13 turbo key ([mod, hid, msHi, msLo], size 4), 16 controller, 17 Razer key, 21 Win8 shortcut.
fwID = AT-101 key position number (e.g. KEY_A 31, KEY_E 19); Synapse maps each Tartarus key to the fwID of its default key.
Mode 03 input: MI_01 COL06 report 06, byte i (1..20) = analog depth of key i (0-255). Thumbstick = arrows, thumb = Alt (MI_00), wheel = MI_02 mouse, in both modes.
