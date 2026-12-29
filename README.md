# Medion MD 85561 (E82001) Slide Scanner on Windows 10/11 — Native WinUSB

**Single ~54 KB native Windows executable (`ScannerDiapos.exe`)** to run the **Medion MD 85561 / Life E82001** slide & negative scanner (`USB\VID_05A9&PID_1550`) on modern **Windows 10 / 11 (24H2)** with:
- **Zero VirtualBox / zero Linux VM / zero Python / zero network ports**
- **Microsoft-signed `WinUSB` driver** (**Memory Integrity / HVCI compatible!**)
- **Instant startup (`< 0.5 s`)**, **~48 MB RAM**
- **Full native 5 MP (`2592×1944`)** **adaptive 3-exposure HDR** (chooses `{0x05,0x12,0x42}`, `{0x0b,0x26,0x88}`, or `{0x18,0x48,0xf9}` automatically from live preview brightness; **~3.55 s** pipelined capture + **~0.64 s** parallel merge/save)
- **Smooth ~33 FPS live alignment preview** (`640×480` RAW8 native mode) with resizable window and image-fitted thirds/crosshair/corner overlay
- **Physical button trigger** (bridge GPIO `0x22` bit 2 + non-blocking release wait + anti-vibration settle delay)
- **Persistent 5-digit numbering** (`diapo_00001.png` up to `99,999`) with recursive subfolder scan and atomic writes (never overwrites sorted slides)
- **Sensor dust removal** (1-click *Calibrer poussières* button with empty-scanner validation, clamped flat-field correction + harmonic Laplacian inpainting in **~40 ms**, leaves `brutes\` untouched)
- **Soft synthesized two-note crystalline chime (`E5 → B5`)** on save
- **Hot-plug safe**, graceful shutdown (turns LED off & finishes active save), rolling `scanner.log`, and **2 simple Desktop shortcuts** for non-technical users

---

## Why Not the Original Driver (or WSL2 / VirtualBox)?

| Approach | Result |
|---|---|
| **Original 2008 driver (`ov550ivx.sys` / `twn2800.ds`)** | Blocked by HVCI (Code 39). Even with HVCI off, DirectShow & TWAIN return **0 frames / blank preview** on Windows 24H2 xHCI. |
| **WSL2 + `usbipd-win`** | Stock WSL2 kernel lacks V4L2 and `gspca`; USB/IP struggles with raw high-bandwidth isochronous streams (`3×1020 B`). |
| **VirtualBox + Debian 13 (`xHCI`)** | Works reliably, **but** needs ~2 GB disk, ~2 GB RAM, and a VM resume/boot. |
| **Native Windows `WinUSB` *(this repo)*** | **~45 KB `.exe`, ~48 MB RAM, `< 0.5 s` startup, 100% HVCI-compatible, `3500/3500` good packets, `0` errors.** |

---

## Architecture (Native `WinUSB`)

```text
[Medion MD 85561 (05a9:1550, OV534/OV550 bridge + OV5611 sensor)]
            │  USB 2.0 High-Speed (isochronous EP 0x81, 3×1020 B = 3060 B/µframe)
            ▼
[Microsoft WinUSB (winusb.sys) — signed, HVCI compatible]
            │  WinUsb_ControlTransfer + WinUsb_ReadIsochPipeAsap (4 × 32 µframes ring)
            ▼
[ScannerDiapos.exe (~45 KB, C# WinForms, zero external deps)]
  ├─ Runs ~33 FPS 640×480 live preview & meters center-crop brightness
  ├─ Polls GPIO reg 0x22 bit 2 (0xef idle → 0xeb pressed; tolerates transient USB hiccups)
  ├─ Waits button release + anti-vibration settle delay
  ├─ Pipelined 5 MP HDR capture via IsochRing (checks bounds, drains aborts, verifies exp order)
  ├─ Parallel demosaic + zero-leak cosine blend + exposure-aware Reinhard tone map + LUT gamma
  ├─ Atomic .tmp PNG save + persistent D5 counter.txt + rolling scanner.log + E5→B5 chime
  └─ Output:
       %USERPROFILE%\Pictures\Diapositives\diapo_00001.png
       %USERPROFILE%\Pictures\Diapositives\brutes\diapo_00001_brute.png
```

---

## Quick Start (New Windows 10/11 PC)

### 1. Bind `WinUSB` to the Scanner (one-time admin step, ~10 s)
1. Install [Zadig](https://zadig.akeo.ie/) (`winget install akeo.ie.Zadig`).
2. Plug in the scanner and launch **Zadig** as administrator.
3. **Options → List All Devices**.
4. Select **`OVT Scanner`** — verify USB ID is **`05A9` / `1550`**.
5. Choose **`WinUSB`** and click **Replace Driver**.

### 2. Build & Install `ScannerDiapos.exe` + Desktop Shortcuts
```powershell
powershell -ExecutionPolicy Bypass -File .\windows\install.ps1
```
This compiles `ScannerDiapos.exe` with Windows's built-in `.NET 4.x csc.exe`, places it in `%USERPROFILE%\MedionScanner\`, creates `%USERPROFILE%\Pictures\Diapositives\brutes\`, and creates 2 Desktop shortcuts:
- **Démarrer le scanner** — instant start, friendly French status window, hot-plug aware. Close the window to stop cleanly.
- **Mes diapositives** — opens `%USERPROFILE%\Pictures\Diapositives`.

---

## Key Hardware & Protocol Discoveries

| Topic | Finding |
|---|---|
| **USB ID** | `05a9:1550` (`FW-07.07.25 USB Camera`), OV534/OV550 bridge + **OV5611** sensor (`0x5611`). |
| **Native resolution** | `2592×1944` Bayer `BGGR8` (`5,038,848` bytes), `bAlternateSetting = 1`, `EP 0x81`, `wMaxPacketSize = 0x13fc` (`3×1020 = 3060 B/µframe`). |
| **Control protocol** | Vendor requests `bmRequestType=0x40` (write) / `0xC0` (read), `bRequest=0x01`, `wValue=0`, `wIndex=reg`, `wLength=1`. SCCB via `0xf1..0xf6`. |
| **Register tables** | Embedded directly in `ScannerDiapos.cs` (derived from `MQT5610RAW.set`: `5610MQT_str53` 2592×1944 & `5610MQT_str61` 640×480). |
| **Physical button** | Bridge register **`0x22` bit 2 (`0x04`)**, active-low (`0xef` idle → `0xeb` pressed). |
| **Vibration fix** | Immediate capture shifts frame by `3 px` and loses up to `8%` sharpness (`LapVar`). Waiting for button release + **`0.6 s` settle delay** locks 5 consecutive button scans to **`dx=0, dy=0`** and **`±0.05%` sharpness**. |
| **Native WinUSB perf** | `4 × 32 µframes` (`391,680 B`) overlapped `IsochRing` via `WinUsb_ReadIsochPipeAsap`: `448 ms/frame` max (`0x11=0x81`; `0x11=0x80` overflows isoch), **~3.55 s** pipelined 3-exp HDR capture, **~0.64 s** parallel processing & PNG save. |
| **33 FPS live preview** | `MQT5610RAW.set` (`5610MQT_str61`) `640×480` RAW8 (`307,200 B`) measured at **`33.2 FPS`**. Switches automatically to `2592×1944` on button press. |
| **Auto HDR bracketing** | Fixed `0x10=0xf9` blew out bright skies (and bare LED clips even at `0x18`: `0x04=84.5`, `0x08=185.8`, `0x10=254.9`). Adaptive 3-exposure bracketing chosen from live preview brightness (**very bright:** `0x05, 0x12, 0x42`; **bright:** `0x0b, 0x26, 0x88`; **normal/dark:** `0x18, 0x48, 0xf9`) with center-crop luminance/WB, exposure-aware `key` (prevents both washed-out bright slides and glowing-beige dark slides), and persistent 5-digit (`D5`) recursive numbering (`counter.txt`). |

---

## Repository Contents

```text
medion-md85561-scanner/
├── README.md                          # Complete documentation (native WinUSB)
├── AGENTS.md                          # Actionable runbook for AI agents
├── LICENSE                            # Open-source license
├── windows/
│   ├── ScannerDiapos.cs               # Single-file native WinUSB GUI + adaptive HDR + preview + chime
│   ├── process_slide.cs               # Standalone demosaicer (kept for batch/offline use)
│   └── install.ps1                    # One-command installer & shortcut creator
├── native-winusb/
│   └── native_probe.cs                # Minimal CLI WinUSB probe & single-shot capture tool
└── reference/
    └── ovt_windows_notes.md           # Legacy 2008 Windows driver diagnostics
```

Re-enable Windows **Memory Integrity (HVCI)** if it was turned off — native `WinUSB` works cleanly with it enabled!
