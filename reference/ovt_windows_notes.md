# Windows Legacy Driver Findings (`USB\VID_05A9&PID_1550`)

This note documents why the original 2008 Windows driver path was abandoned in favor of the native user-mode `WinUSB` solution. Do **not** waste time retrying the 2008 Windows driver on Windows 10/11 24H2.

## Hardware Identification
- **Product:** Medion MD 85561 / Life E82001 (rebranded OmniVision / VEHO Filmscanner)
- **USB VID:PID:** `05a9:1550` (`bcdDevice = 0x0100`, USB 2.0 High Speed 480 Mbps)
- **USB Strings:** `Manufacturer: FW-07.07.25`, `Product: USB Camera`
- **Bridge chip:** OmniVision OV534 / OV550 (`ov550ivx.sys` family)
- **CMOS Sensor:** OmniVision **OV5611** (sensor ID `0x5611`, 5 MP native: `2592 x 1944`)
- **Endpoints:**
  - `bAlternateSetting 0`: EP `0x83` IN Interrupt (4 bytes), EP `0x81` IN Isochronous (0 bytes)
  - `bAlternateSetting 1`: EP `0x83` IN Interrupt (4 bytes), EP `0x81` IN Isochronous (`0x13fc` = `3 x 1020 bytes` high-bandwidth)

## What Happened on Windows 10 IoT Enterprise LTSC 2024 (`24H2`, Build 26100)
1. **With Memory Integrity (HVCI) enabled:**
   - Legacy driver `ov550ivx.inf` / `ov550ivx.sys` (x64, v5.2.5500.35, dated 2008-02-21) failed to load with **Code 39 (`CM_PROB_DRIVER_FAILED_LOAD`, `0xC000007B`)**.
2. **With Memory Integrity disabled:**
   - `ov550ivx.sys` loaded cleanly (`Status: Started`, no Device Manager error).
   - DirectShow (both x64 and x86) enumerated `OVT Scanner` and negotiated `2592x1944` and `640x480`, but received **0 frames** (`Wait=False frames=0`).
   - WIA reported 0 devices.
   - TWAIN 32-bit driver (`C:\Windows\TWAIN_32\omcam\twn2800.ds`):
     - `ShowUI = 0` crashed with `AccessViolationException` in `MSG_ENABLEDS`.
     - `ShowUI = 1` opened the UI with a **completely blank preview** and empty Snapshot.
   - Root cause: 2008 high-bandwidth USB 2.0 isochronous kernel driver incompatibility with modern Intel USB 3.1 xHCI controllers / Windows 24H2.

## Useful Data Extracted From the Vendor Profile (`MQT5610RAW.set`)
Even though `ov550ivx.sys` itself didn't stream on Windows 24H2, its bundled `.set` file gave us the exact bridge + sensor registers, which are now embedded in `ScannerDiapos.cs` and `native_probe.cs`:
- **Version check:** `60,0a,ff,56` / `60,0b,f0,10` (matches sensor ID `0x5611`)
- **Full 2592×1944 section:** `5610MQT_str53` (`RawFrameLength = 0x004d5704`, `AlternateSetting = 1`, `HeaderPerSize = 0x3fc`, `SourceDataFormat = RAW8`)
- **640×480 preview section:** `5610MQT_str61` (~33 FPS)
- **Key difference vs upstream Linux `ov562x`:**
  - `ov562x_init`: `8a=0x90, 8b=0x06` (2592×1680)
  - Vendor profile: `8a=0x98, 8b=0x07` (**2592×1944**) plus `f1=0x60`
- **Physical Button Signal:**
  - Although the vendor profile mentions `31,04,04` (`WDM still image GPIO signal latch response`), empirically on this hardware pressing the physical button pulls **bridge register `0x22` bit 2 (`0x04`) active-low**:
    - Idle: `0xef`
    - Pressed: `0xeb` (~130–150 ms pulse)
  - Readable via vendor control transfer (`bmRequestType=0xC0, bRequest=0x01, wValue=0, wIndex=0x22, wLength=1`) without claiming the streaming interface.
