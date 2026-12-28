# Medion MD 85561 / Life E82001 Slide Scanner — Native Windows (WinUSB)

A **single ~38 KB native Windows executable** (`ScannerDiapos.exe`) to run the **Medion MD 85561 / Life E82001** slide & negative scanner (`USB\VID_05A9&PID_1550`) on modern **Windows 10 / 11 (24H2)** with:

- **Zero VirtualBox / zero Linux VM / zero Python / zero network ports**
- **Microsoft-signed `WinUSB` driver** — **Memory Integrity / HVCI compatible**
- **Instant startup (`< 0.5 s`)**, **~45 MB RAM**
- **Full native 5 MP (`2592×1944`)** with **3-exposure automatic HDR** (`0x18`, `0x48`, `0xf9` — about **+4 stops** of dynamic range; recovers bright sky detail while preserving shadows)
- **Smooth ~33 FPS live alignment preview** (`640×480` RAW8 native mode) with optional thirds / crosshair / corner guides
- **Physical button trigger** (bridge GPIO `0x22` bit 2 + non-blocking release wait + `0.6 s` anti-vibration settle delay)
- **Soft synthesized two-note chime** on save
- **Hot-plug safe** with **2 simple Desktop shortcuts** for non-technical users

---

## Compatibility

- **OS:** Windows 10 / 11 x64 (tested on Windows 10 IoT Enterprise LTSC 2024 24H2, build 26100, Intel USB 3.1 xHCI).
- **Scanner:** USB `05A9:1550` — OmniVision OV534/OV550 bridge + **OV5611** CMOS sensor.
- **Driver:** Microsoft `WinUSB` (`winusb.sys`) bound to the scanner with [Zadig](https://zadig.akeo.ie/).
- **Build dependency:** only the `.NET Framework 4.x` compiler built into Windows (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`).

---

## Why Not the Original Driver (or WSL2 / VirtualBox)?

| Approach | Result |
|---|---|
| **Original 2008 driver (`ov550ivx.sys` / `twn2800.ds`)** | Blocked by HVCI (Code 39). Even with HVCI off, DirectShow & TWAIN return **0 frames / blank preview** on Windows 24H2 xHCI. |
| **WSL2 + `usbipd-win`** | Stock WSL2 kernel lacks V4L2 and `gspca`; USB/IP struggles with raw high-bandwidth isochronous streams (`3×1020 B`). |
| **VirtualBox + Debian 13 (`xHCI`)** | Works reliably, **but** needs ~2 GB disk, ~2 GB RAM, and a VM resume/boot. |
| **Native Windows `WinUSB` *(this repo)*** | **~38 KB `.exe`, ~45 MB RAM, `< 0.5 s` startup, 100% HVCI-compatible, `3500/3500` good packets, `0` errors.** |

---

## Architecture (Native `WinUSB`)

```text
[Medion MD 85561 (05a9:1550, OV534/OV550 bridge + OV5611 sensor)]
            │  USB 2.0 High-Speed (isochronous EP 0x81, 3×1020 B = 3060 B/µframe)
            ▼
[Microsoft WinUSB (winusb.sys) — signed, HVCI compatible]
            │  WinUsb_ControlTransfer + WinUsb_ReadIsochPipeAsap (4 × 32 µframes ring)
            ▼
[ScannerDiapos.exe (single-file C# WinForms, zero external deps)]
  ├─ Initializes bridge & OV5611 (2592×1944 register tables embedded in source)
  ├─ Runs a ~33 FPS 640×480 RAW8 live preview (toggleable alignment guides)
  ├─ Polls GPIO reg 0x22 bit 2 (0xef idle → 0xeb pressed) every 40 ms
  ├─ Waits button release + 0.6 s anti-vibration settle delay
  ├─ Captures 3 full 5 MP frames at exposures 0x18 / 0x48 / 0xf9 on one continuous stream
  ├─ Parses 12-byte OV534 payload headers → 5,038,848-byte Bayer BGGR8 frames
  ├─ Linear HDR merge + highlight white balance + Reinhard tone map, then
  │  demosaic BGGR8 → rotate 90° CCW → save PNG
  ├─ Saves final + raw PNGs & plays soft E5→B5 chime
  └─ Output:
       %USERPROFILE%\Pictures\Diapositives\diapo_NNN.png
       %USERPROFILE%\Pictures\Diapositives\brutes\diapo_NNN_brute.png
```

---

## Quick Start (New Windows 10/11 PC)

### 1. Bind `WinUSB` to the scanner (one-time admin step, ~10 s)

1. Plug in the scanner.
2. Install [Zadig](https://zadig.akeo.ie/) (`winget install --id akeo.ie.Zadig -e`).
3. Launch **Zadig** as administrator.
4. **Options → List All Devices**.
5. Select **`OVT Scanner`** — verify the USB ID is **`05A9` / `1550`**.
6. Choose **`WinUSB`** as the target driver and click **Replace Driver**.

> Binding WinUSB replaces the old 2008 kernel driver. It is reversible at any time from Device Manager.

### 2. Build & Install `ScannerDiapos.exe` + Desktop Shortcuts

From the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File .\windows\install.ps1
```

This compiles `ScannerDiapos.exe` with Windows's built-in `.NET 4.x csc.exe`, places it in `%USERPROFILE%\MedionScanner\`, creates `%USERPROFILE%\Pictures\Diapositives\brutes\`, and creates 2 Desktop shortcuts:

- **Démarrer le scanner** — instant start, friendly French status window, hot-plug aware.
- **Mes diapositives** — opens `%USERPROFILE%\Pictures\Diapositives`.

If WinUSB is not bound yet, the installer detects it and can optionally install Zadig (`-InstallZadig`).

### 3. Scan

1. Double-click **Démarrer le scanner** and wait for **« ✓ Scanner prêt ! »**.
2. Insert a slide and align the rail using the live preview.
3. Press the physical button on the scanner. The app waits for release + `0.6 s`, captures the 3-exposure HDR frame, returns to live preview, saves both PNGs and plays the chime.
4. Close the window to stop cleanly (the LED is turned off and the USB device is released).

---

## CLI Probe (optional hardware check)

`native-winusb/native_probe.cs` is a minimal command-line capture tool used to validate the device and the WinUSB binding:

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /target:exe /codepage:65001 /optimize+ /r:System.Drawing.dll /out:native_probe.exe .\native-winusb\native_probe.cs
.\native_probe.exe diapo_native.png
```

Expected output includes `Sensor ID: 0x5611`, `3500/3500` good packets, `badHdr=0`, `errPkts=0`, and `FRAME COMPLETE` (`5,038,848` bytes). Pass `--probe` as the second argument to only probe the device without capturing.

---

## Repository Contents

```text
.
├── README.md                          # This documentation
├── AGENTS.md                          # Actionable runbook for AI agents
├── LICENSE                            # MIT license
├── windows/
│   ├── ScannerDiapos.cs               # Final native WinUSB GUI + preview + HDR capture + chime
│   ├── process_slide.cs               # Standalone BGGR demosaicer (offline/batch use)
│   └── install.ps1                    # One-command builder + shortcut creator
├── native-winusb/
│   └── native_probe.cs                # Minimal CLI WinUSB probe & single-shot capture tool
└── reference/
    └── ovt_windows_notes.md           # Diagnostics of the original 2008 Windows driver
```

The app is built entirely from source. No prebuilt executables are distributed in this repository.

---

## Key Hardware & Protocol Discoveries

| Topic | Finding |
|---|---|
| **USB ID** | `05a9:1550` (`FW-07.07.25 USB Camera`), OV534/OV550 bridge + **OV5611** sensor (`0x5611`). |
| **Native resolution** | `2592×1944` Bayer `BGGR8` (`5,038,848` bytes), `bAlternateSetting = 1`, `EP 0x81`, `wMaxPacketSize = 0x13fc` (`3×1020 = 3060 B/µframe`). |
| **Control protocol** | Vendor requests `bmRequestType=0x40` (write) / `0xC0` (read), `bRequest=0x01`, `wValue=0`, `wIndex=reg`, `wLength=1`. SCCB via `0xf1..0xf6`. |
| **Register tables** | Embedded in `ScannerDiapos.cs` / `native_probe.cs`; extracted from the vendor profile `MQT5610RAW.set` shipped with the original driver (`5610MQT_str53` for 5 MP, `5610MQT_str61` for 640×480). |
| **Physical button** | Bridge register **`0x22` bit 2 (`0x04`)**, active-low (`0xef` idle → `0xeb` pressed). |
| **Vibration fix** | Immediate capture shifts frame by `3 px` and loses up to `8%` sharpness (`LapVar`). Waiting for button release + **`0.6 s` settle delay** locks consecutive button scans to **`dx=0, dy=0`** and **`±0.05%` sharpness**. |
| **Native WinUSB perf** | `4 × 32 µframes` (`391,680 B`) overlapped ring via `WinUsb_ReadIsochPipeAsap`: **`3500/3500` good packets, `badHdr=0`, `errPkts=0`, `1177 ms`**. |
| **33 FPS live preview** | `640×480` RAW8 (`307,200 B`) measured at **`33.2 FPS`**. Switches automatically to `2592×1944` on button press. |
| **Auto HDR bracketing** | Fixed `0x10=0xf9` blew out 45% of bright skies. Bracketing **`0x10 = 0x18, 0x48, 0xf9`** yields **`16.65×` (+4 stops)** dynamic range with linear radiance merge, cosine ramp (zero seam), highlight white balance (removes LED cyan cast), and extended Reinhard tone map. |
| **Capture speed** | About **4.5 s** total per slide after button release (bracketing pipeline ~3.55 s + parallel HDR/demosaic/PNG save ~0.65 s). |
| **Orientation** | Output is rotated 90° counter-clockwise for vertical slides (see `SaveUprightPng` / `RotateFlipType` in `ScannerDiapos.cs` to change). |

---

## Troubleshooting

| Symptom | Fix |
|---|---|
| Scanner shows a yellow warning icon or Code 39 | The old 2008 driver is still bound. Bind **WinUSB** with Zadig (step 1). |
| `install.ps1` says WinUSB is not active | Re-run Zadig for `OVT Scanner` (`05A9 1550`), target `WinUSB`, then replug the scanner. |
| No scanner found in the app | Check the USB cable/port, confirm `VID_05A9&PID_1550` is present and uses `WinUSB` (class `USBDevice`), then restart the app. |
| Preview works but the button does nothing | Make sure the scanner is not in use by another program; the app polls register `0x22` continuously. Try pressing once and waiting ~1 s. |
| Output looks sideways or mirrored | Adjust the rotation/flip in `SaveUprightPng` and rebuild. |
| `csc.exe` not found | Enable/install **.NET Framework 4.x** (included by default on Windows 10/11). |

---

## Notes & Disclaimer

- This is an independent community project, **not affiliated with or endorsed by Medion, Life, OmniVision, or any scanner vendor**.
- The register tables used by the app were extracted from the original vendor profile for interoperability with hardware you already own. No vendor binaries or profiles are redistributed here.
- `Zadig` is a separate third-party tool; download it from its official website.
- Use at your own risk: binding a different USB driver and running low-level USB transfers are done at your own responsibility.

## License

MIT — see [LICENSE](LICENSE).
