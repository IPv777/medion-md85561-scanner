using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace MedionWinUsb
{
    static class Native
    {
        public const uint DIGCF_PRESENT = 0x02;
        public const uint DIGCF_DEVICEINTERFACE = 0x10;
        public const uint GENERIC_READ = 0x80000000;
        public const uint GENERIC_WRITE = 0x40000000;
        public const uint FILE_SHARE_READ = 1;
        public const uint FILE_SHARE_WRITE = 2;
        public const uint OPEN_EXISTING = 3;
        public const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        public const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        public const int ERROR_IO_PENDING = 997;

        public const byte PIPE_TYPE_ISOCHRONOUS = 1;
        public const int PIPE_TRANSFER_TIMEOUT = 0x03;

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct WINUSB_SETUP_PACKET
        {
            public byte RequestType;
            public byte Request;
            public ushort Value;
            public ushort Index;
            public ushort Length;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WINUSB_PIPE_INFORMATION_EX
        {
            public int PipeType;
            public byte PipeId;
            public ushort MaximumPacketSize;
            public byte Interval;
            public uint MaximumBytesPerInterval;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct USB_INTERFACE_DESCRIPTOR
        {
            public byte bLength;
            public byte bDescriptorType;
            public byte bInterfaceNumber;
            public byte bAlternateSetting;
            public byte bNumEndpoints;
            public byte bInterfaceClass;
            public byte bInterfaceSubClass;
            public byte bInterfaceProtocol;
            public byte iInterface;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct USBD_ISO_PACKET_DESCRIPTOR
        {
            public uint Offset;
            public uint Length;
            public int Status;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct OVERLAPPED
        {
            public IntPtr Internal;
            public IntPtr InternalHigh;
            public uint Offset;
            public uint OffsetHigh;
            public IntPtr hEvent;
        }

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiEnumDeviceInterfaces(IntPtr devInfoSet, IntPtr devInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA devInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr devInfoSet, ref SP_DEVICE_INTERFACE_DATA devInterfaceData, IntPtr detailData, uint detailDataSize, out uint requiredSize, IntPtr devInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr devInfoSet);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr CreateFile(string fileName, uint access, uint shareMode, IntPtr secAttr, uint creation, uint flagsAndAttr, IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr CreateEvent(IntPtr secAttr, bool manualReset, bool initialState, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ResetEvent(IntPtr hEvent);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForMultipleObjects(uint count, IntPtr[] handles, bool waitAll, uint timeoutMs);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_Initialize(IntPtr deviceHandle, out IntPtr interfaceHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_Free(IntPtr interfaceHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_QueryInterfaceSettings(IntPtr interfaceHandle, byte altSettingNumber, out USB_INTERFACE_DESCRIPTOR desc);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_SetCurrentAlternateSetting(IntPtr interfaceHandle, byte altSettingNumber);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_QueryPipeEx(IntPtr interfaceHandle, byte altSettingNumber, byte pipeIndex, out WINUSB_PIPE_INFORMATION_EX pipeInfo);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_ControlTransfer(IntPtr interfaceHandle, WINUSB_SETUP_PACKET setupPacket, byte[] buffer, uint bufferLength, out uint lengthTransferred, IntPtr overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_RegisterIsochBuffer(IntPtr interfaceHandle, byte pipeId, IntPtr buffer, uint bufferLength, out IntPtr isochBufferHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_UnregisterIsochBuffer(IntPtr isochBufferHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_ReadIsochPipeAsap(IntPtr isochBufferHandle, uint offset, uint length, bool continueStream, uint numberOfPackets, IntPtr isoPacketDescriptors, IntPtr overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_GetOverlappedResult(IntPtr interfaceHandle, IntPtr overlapped, out uint bytesTransferred, bool wait);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_AbortPipe(IntPtr interfaceHandle, byte pipeId);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_ResetPipe(IntPtr interfaceHandle, byte pipeId);
    }

    class Program
    {
        const int WIDTH = 2592;
        const int HEIGHT = 1944;
        const int FRAME_SIZE = WIDTH * HEIGHT; // 5,038,848
        const ushort OV534_REG_ADDRESS = 0xf1;
        const ushort OV534_REG_SUBADDR = 0xf2;
        const ushort OV534_REG_WRITE = 0xf3;
        const ushort OV534_REG_READ = 0xf4;
        const ushort OV534_REG_OPERATION = 0xf5;
        const ushort OV534_REG_STATUS = 0xf6;
        const byte OV534_OP_WRITE_3 = 0x37;
        const byte OV534_OP_WRITE_2 = 0x33;
        const byte OV534_OP_READ_2 = 0xf9;

        const byte UVC_STREAM_ERR = 0x40;
        const byte UVC_STREAM_PTS = 0x04;
        const byte UVC_STREAM_EOF = 0x02;
        const byte UVC_STREAM_FID = 0x01;

        static readonly byte[,] OV5611_BRIDGE_INIT = new byte[,] {
            {0xf1, 0x60},
            {0x88, 0x20}, {0x89, 0x0a}, {0x8a, 0x98}, {0x8b, 0x07},
            {0x8c, 0x01}, {0x8d, 0x10},
            {0x1c, 0x00}, {0x1d, 0x48}, {0x1d, 0x00}, {0x1d, 0xff},
            {0x1c, 0x0a}, {0x1d, 0x2e}, {0x1d, 0x1e},
        };

        static readonly byte[,] OV5611_SENSOR_INIT = new byte[,] {
            {0x12, 0x80}, {0x13, 0xc0}, {0x00, 0x08}, {0x01, 0x80}, {0x02, 0x80},
            {0x09, 0x00}, {0x0e, 0x00}, {0x0d, 0x31}, {0x0f, 0x42}, {0x14, 0xc2},
            {0x15, 0x00}, {0x35, 0x48}, {0x36, 0x20}, {0x37, 0x04}, {0x38, 0xd3},
            {0x39, 0x00}, {0x3b, 0x18}, {0x3c, 0x1f}, {0x44, 0x00}, {0x49, 0x19},
            {0x4b, 0x08}, {0x4c, 0x30}, {0x4d, 0x00}, {0x4e, 0x0f}, {0x4f, 0x0a},
            {0x50, 0x4f}, {0x11, 0x81}, {0x12, 0x00}, {0x10, 0xf9}, {0x17, 0x10},
            {0x18, 0xb2}, {0x1b, 0x00}, {0x33, 0x69}, {0x34, 0x5f}, {0x48, 0x40},
            {0x3b, 0x08}, {0x4e, 0x07}, {0x1b, 0x00},
        };

        static IntPtr hUsb = IntPtr.Zero;
        static int usbErr = 0;

        static bool RegW(ushort reg, byte val)
        {
            if (usbErr != 0) return false;
            var sp = new Native.WINUSB_SETUP_PACKET { RequestType = 0x40, Request = 0x01, Value = 0, Index = reg, Length = 1 };
            byte[] buf = new byte[] { val };
            uint xfer;
            if (!Native.WinUsb_ControlTransfer(hUsb, sp, buf, 1, out xfer, IntPtr.Zero))
            {
                usbErr = Marshal.GetLastWin32Error();
                Console.WriteLine("reg_w(0x" + reg.ToString("x2") + ", 0x" + val.ToString("x2") + ") FAILED err=" + usbErr);
                return false;
            }
            return true;
        }

        static byte RegR(ushort reg)
        {
            if (usbErr != 0) return 0;
            var sp = new Native.WINUSB_SETUP_PACKET { RequestType = 0xC0, Request = 0x01, Value = 0, Index = reg, Length = 1 };
            byte[] buf = new byte[1];
            uint xfer;
            if (!Native.WinUsb_ControlTransfer(hUsb, sp, buf, 1, out xfer, IntPtr.Zero))
            {
                usbErr = Marshal.GetLastWin32Error();
                Console.WriteLine("reg_r(0x" + reg.ToString("x2") + ") FAILED err=" + usbErr);
                return 0;
            }
            return buf[0];
        }

        static bool SccbCheckStatus()
        {
            for (int i = 0; i < 5; i++)
            {
                Thread.Sleep(20);
                byte d = RegR(OV534_REG_STATUS);
                if (d == 0x00) return true;
                if (d == 0x04) return false;
            }
            return false;
        }

        static void SccbW(byte reg, byte val)
        {
            RegW(OV534_REG_SUBADDR, reg);
            RegW(OV534_REG_WRITE, val);
            RegW(OV534_REG_OPERATION, OV534_OP_WRITE_3);
            if (!SccbCheckStatus())
                Console.WriteLine("sccb_write(0x" + reg.ToString("x2") + ") status failed");
        }

        static byte SccbR(byte reg)
        {
            RegW(OV534_REG_SUBADDR, reg);
            RegW(OV534_REG_OPERATION, OV534_OP_WRITE_2);
            SccbCheckStatus();
            RegW(OV534_REG_OPERATION, OV534_OP_READ_2);
            SccbCheckStatus();
            return RegR(OV534_REG_READ);
        }

        static void SetLed(bool on)
        {
            byte d = RegR(0x21);
            d |= 0x80;
            RegW(0x21, d);
            d = RegR(0x23);
            if (on) d |= 0x80; else d &= 0x7f;
            RegW(0x23, d);
            if (!on)
            {
                d = RegR(0x21);
                d &= 0x7f;
                RegW(0x21, d);
            }
        }

        static List<Guid> FindInterfaceGuidsFromRegistry()
        {
            var list = new List<Guid>();
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB\VID_05A9&PID_1550"))
                {
                    if (key == null) return list;
                    foreach (var inst in key.GetSubKeyNames())
                    {
                        using (var dp = key.OpenSubKey(inst + @"\Device Parameters"))
                        {
                            if (dp == null) continue;
                            var multi = dp.GetValue("DeviceInterfaceGUIDs") as string[];
                            if (multi != null)
                            {
                                foreach (var s in multi)
                                {
                                    Guid g;
                                    if (Guid.TryParse(s, out g) && !list.Contains(g)) list.Add(g);
                                }
                            }
                            var single = dp.GetValue("DeviceInterfaceGUID") as string;
                            if (single != null)
                            {
                                Guid g;
                                if (Guid.TryParse(single, out g) && !list.Contains(g)) list.Add(g);
                            }
                        }
                    }
                }
            }
            catch { }
            // Also try standard USB device GUID
            Guid std = new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED");
            if (!list.Contains(std)) list.Add(std);
            return list;
        }

        static string FindDevicePath(Guid ifaceGuid)
        {
            Guid g = ifaceGuid;
            IntPtr set = Native.SetupDiGetClassDevs(ref g, null, IntPtr.Zero, Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
            if (set == new IntPtr(-1)) return null;
            try
            {
                uint idx = 0;
                while (true)
                {
                    var data = new Native.SP_DEVICE_INTERFACE_DATA();
                    data.cbSize = (uint)Marshal.SizeOf(data);
                    if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, idx++, ref data))
                        break;
                    uint req = 0;
                    Native.SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req == 0) continue;
                    IntPtr detail = Marshal.AllocHGlobal((int)req);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        uint dummy;
                        if (Native.SetupDiGetDeviceInterfaceDetail(set, ref data, detail, req, out dummy, IntPtr.Zero))
                        {
                            string path = Marshal.PtrToStringAuto(IntPtr.Add(detail, 4));
                            if (path != null && path.IndexOf("vid_05a9", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                path.IndexOf("pid_1550", StringComparison.OrdinalIgnoreCase) >= 0)
                                return path;
                        }
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
            return null;
        }

        // Frame assembler matching ov534_9.c sd_pkt_scan
        class FrameAssembler
        {
            public byte[] Frame = new byte[FRAME_SIZE];
            public int Pos = 0;
            public bool InFrame = false;
            public bool Complete = false;
            public uint LastPts = 0;
            public byte LastFid = 0;
            public int BadHeaders = 0;
            public int GoodPackets = 0;
            public int FramesStarted = 0;
            public int FramesCompleted = 0;
            public int TargetFrames = 1;
            public byte[] CompletedFrame = null;

            public void Scan(byte[] data, int totalLen)
            {
                int offset = 0;
                int remaining = totalLen;
                const int payloadMax = 2040;
                while (remaining > 0 && !Complete)
                {
                    int len = Math.Min(remaining, payloadMax);
                    if (len < 12 || data[offset] != 12)
                    {
                        BadHeaders++;
                        InFrame = false;
                        break;
                    }
                    byte flags = data[offset + 1];
                    if ((flags & UVC_STREAM_ERR) != 0 || (flags & UVC_STREAM_PTS) == 0)
                    {
                        BadHeaders++;
                        InFrame = false;
                    }
                    else
                    {
                        GoodPackets++;
                        uint pts = (uint)(data[offset + 2] | (data[offset + 3] << 8) | (data[offset + 4] << 16) | (data[offset + 5] << 24));
                        byte fid = (byte)(flags & UVC_STREAM_FID);
                        int payLen = len - 12;

                        if (pts != LastPts || fid != LastFid)
                        {
                            if (InFrame && Pos == FRAME_SIZE)
                            {
                                OnFrameComplete();
                                if (Complete) return;
                            }
                            LastPts = pts;
                            LastFid = fid;
                            Pos = 0;
                            InFrame = true;
                            FramesStarted++;
                            if (payLen > 0 && payLen <= FRAME_SIZE)
                            {
                                Buffer.BlockCopy(data, offset + 12, Frame, 0, payLen);
                                Pos = payLen;
                            }
                        }
                        else if (InFrame)
                        {
                            if (payLen > 0 && Pos + payLen <= FRAME_SIZE)
                            {
                                Buffer.BlockCopy(data, offset + 12, Frame, Pos, payLen);
                                Pos += payLen;
                            }
                            if ((flags & UVC_STREAM_EOF) != 0)
                            {
                                LastPts = 0;
                                if (Pos == FRAME_SIZE)
                                {
                                    OnFrameComplete();
                                    if (Complete) return;
                                }
                                else
                                {
                                    Console.WriteLine("  EOF partial frame: " + Pos + " / " + FRAME_SIZE);
                                    InFrame = false;
                                }
                            }
                        }
                    }
                    offset += len;
                    remaining -= len;
                }
            }

            void OnFrameComplete()
            {
                FramesCompleted++;
                Console.WriteLine("  FRAME COMPLETE #" + FramesCompleted + " len=" + Pos);
                InFrame = false;
                if (FramesCompleted >= TargetFrames)
                {
                    CompletedFrame = new byte[FRAME_SIZE];
                    Buffer.BlockCopy(Frame, 0, CompletedFrame, 0, FRAME_SIZE);
                    Complete = true;
                }
            }
        }

        static void SaveDemosaiced(byte[] raw, string outPath)
        {
            byte[] lut = new byte[256];
            for (int v = 0; v < 256; v++)
                lut[v] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(Math.Pow(v / 255.0, 1.0 / 1.75) * 255.0)));

            using (var bmp = new Bitmap(WIDTH, HEIGHT, PixelFormat.Format24bppRgb))
            {
                var bd = bmp.LockBits(new Rectangle(0, 0, WIDTH, HEIGHT), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                byte[] row = new byte[WIDTH * 3];
                for (int y = 0; y < HEIGHT; y++)
                {
                    int yt = y > 0 ? y - 1 : y + 1;
                    int yb = y < HEIGHT - 1 ? y + 1 : y - 1;
                    int py = y & 1;
                    for (int x = 0; x < WIDTH; x++)
                    {
                        int xl = x > 0 ? x - 1 : x + 1;
                        int xr = x < WIDTH - 1 ? x + 1 : x - 1;
                        int p0 = raw[y * WIDTH + x];
                        int l = raw[y * WIDTH + xl], ri = raw[y * WIDTH + xr];
                        int t = raw[yt * WIDTH + x], bt = raw[yb * WIDTH + x];
                        int tl = raw[yt * WIDTH + xl], tr = raw[yt * WIDTH + xr];
                        int bl = raw[yb * WIDTH + xl], br = raw[yb * WIDTH + xr];
                        int r, g, b;
                        int px = x & 1;
                        if (py == 0 && px == 0) { b = p0; g = (l + ri + t + bt) >> 2; r = (tl + tr + bl + br) >> 2; }
                        else if (py == 1 && px == 1) { r = p0; g = (l + ri + t + bt) >> 2; b = (tl + tr + bl + br) >> 2; }
                        else if (py == 1 && px == 0) { g = p0; r = (l + ri) >> 1; b = (t + bt) >> 1; }
                        else { g = p0; b = (l + ri) >> 1; r = (t + bt) >> 1; }

                        double brv = lut[b], grv = lut[g], rrv = lut[r];
                        double lum = 0.299 * rrv + 0.587 * grv + 0.114 * brv;
                        int i = x * 3;
                        row[i] = Clamp(lum + (brv - lum) * 1.15);
                        row[i + 1] = Clamp(lum + (grv - lum) * 1.15);
                        row[i + 2] = Clamp(lum + (rrv - lum) * 1.15);
                    }
                    Marshal.Copy(row, 0, IntPtr.Add(bd.Scan0, y * bd.Stride), WIDTH * 3);
                }
                bmp.UnlockBits(bd);
                bmp.RotateFlip(RotateFlipType.Rotate270FlipNone);
                bmp.Save(outPath, ImageFormat.Png);
            }
        }

        static byte Clamp(double v) { return (byte)(v < 0 ? 0 : (v > 255 ? 255 : Math.Round(v))); }

        static void Main(string[] args)
        {
            string outPng = args.Length > 0 ? args[0] : "diapo_native.png";
            bool probeOnly = args.Length > 1 && args[1] == "--probe";

            var guids = FindInterfaceGuidsFromRegistry();
            string path = null;
            Guid usedGuid = Guid.Empty;
            foreach (var g in guids)
            {
                Console.WriteLine("Trying interface GUID: " + g);
                path = FindDevicePath(g);
                if (path != null) { usedGuid = g; break; }
            }
            if (path == null)
            {
                Console.WriteLine("ERROR: Medion scanner (05a9:1550) WinUSB interface not found. Is WinUSB installed via Zadig?");
                Environment.ExitCode = 1;
                return;
            }
            Console.WriteLine("FOUND: " + path);

            IntPtr hDev = Native.CreateFile(path, Native.GENERIC_READ | Native.GENERIC_WRITE,
                Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING,
                Native.FILE_ATTRIBUTE_NORMAL | Native.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (hDev == new IntPtr(-1))
            {
                Console.WriteLine("CreateFile FAILED err=" + Marshal.GetLastWin32Error());
                Environment.ExitCode = 2;
                return;
            }

            if (!Native.WinUsb_Initialize(hDev, out hUsb))
            {
                Console.WriteLine("WinUsb_Initialize FAILED err=" + Marshal.GetLastWin32Error());
                Native.CloseHandle(hDev);
                Environment.ExitCode = 3;
                return;
            }

            try
            {
                // Init bridge & probe sensor ID
                RegW(0xe7, 0x3a);
                RegW(0xe0, 0x08);
                Thread.Sleep(100);
                RegW(OV534_REG_ADDRESS, 0x60);
                SccbW(0x12, 0x80);
                Thread.Sleep(10);
                SccbR(0x0a);
                int sensorId = SccbR(0x0a) << 8;
                SccbR(0x0b);
                sensorId |= SccbR(0x0b);
                Console.WriteLine("Sensor ID: 0x" + sensorId.ToString("x4") + "  reg(0x22)=0x" + RegR(0x22).ToString("x2"));

                // Apply OV5611 2592x1944 tables from MQT5610RAW.set
                for (int i = 0; i < OV5611_BRIDGE_INIT.GetLength(0); i++)
                    RegW(OV5611_BRIDGE_INIT[i, 0], OV5611_BRIDGE_INIT[i, 1]);
                for (int i = 0; i < OV5611_SENSOR_INIT.GetLength(0); i++)
                    SccbW(OV5611_SENSOR_INIT[i, 0], OV5611_SENSOR_INIT[i, 1]);
                RegW(0xe0, 0x00);

                // Query AltSetting 1
                Native.USB_INTERFACE_DESCRIPTOR idesc;
                Native.WinUsb_QueryInterfaceSettings(hUsb, 1, out idesc);
                Console.WriteLine("Alt 1: numEndpoints=" + idesc.bNumEndpoints);

                byte isochPipe = 0;
                uint bytesPerInterval = 0;
                for (byte pi = 0; pi < idesc.bNumEndpoints; pi++)
                {
                    Native.WINUSB_PIPE_INFORMATION_EX pinfo;
                    if (Native.WinUsb_QueryPipeEx(hUsb, 1, pi, out pinfo))
                    {
                        Console.WriteLine("  Pipe[" + pi + "]: id=0x" + pinfo.PipeId.ToString("x2") +
                            " type=" + pinfo.PipeType + " maxPkt=0x" + pinfo.MaximumPacketSize.ToString("x4") +
                            " interval=" + pinfo.Interval + " bytesPerInterval=" + pinfo.MaximumBytesPerInterval);
                        if (pinfo.PipeType == Native.PIPE_TYPE_ISOCHRONOUS && (pinfo.PipeId & 0x80) != 0)
                        {
                            isochPipe = pinfo.PipeId;
                            bytesPerInterval = pinfo.MaximumBytesPerInterval;
                            if (bytesPerInterval == 0)
                            {
                                int pkt = pinfo.MaximumPacketSize & 0x7ff;
                                int mult = ((pinfo.MaximumPacketSize >> 11) & 3) + 1;
                                bytesPerInterval = (uint)(pkt * mult);
                            }
                        }
                    }
                }

                if (probeOnly) return;
                if (isochPipe == 0 || bytesPerInterval == 0)
                {
                    Console.WriteLine("ERROR: No IN isochronous pipe found.");
                    return;
                }

                // Switch to AltSetting 1 & register 4 overlapped isoch transfers (32 microframes = 4ms each)
                if (!Native.WinUsb_SetCurrentAlternateSetting(hUsb, 1))
                {
                    Console.WriteLine("SetCurrentAlternateSetting(1) FAILED err=" + Marshal.GetLastWin32Error());
                    return;
                }

                const int NUM_TRANSFERS = 4;
                const uint PKTS_PER_XFER = 32; // multiple of 8 microframes
                uint xferBytes = PKTS_PER_XFER * bytesPerInterval;
                uint totalBytes = xferBytes * NUM_TRANSFERS;
                Console.WriteLine("Isoch ring: " + NUM_TRANSFERS + " x " + PKTS_PER_XFER + " pkts x " + bytesPerInterval + "B = " + totalBytes + "B");

                IntPtr bigBuf = Marshal.AllocHGlobal((int)totalBytes);
                IntPtr isochHandle;
                if (!Native.WinUsb_RegisterIsochBuffer(hUsb, isochPipe, bigBuf, totalBytes, out isochHandle))
                {
                    Console.WriteLine("WinUsb_RegisterIsochBuffer FAILED err=" + Marshal.GetLastWin32Error());
                    Marshal.FreeHGlobal(bigBuf);
                    return;
                }

                int descSize = Marshal.SizeOf(typeof(Native.USBD_ISO_PACKET_DESCRIPTOR));
                int ovSize = Marshal.SizeOf(typeof(Native.OVERLAPPED));
                IntPtr[] descPtrs = new IntPtr[NUM_TRANSFERS];
                IntPtr[] ovPtrs = new IntPtr[NUM_TRANSFERS];
                IntPtr[] events = new IntPtr[NUM_TRANSFERS];

                for (int i = 0; i < NUM_TRANSFERS; i++)
                {
                    descPtrs[i] = Marshal.AllocHGlobal((int)(PKTS_PER_XFER * descSize));
                    ovPtrs[i] = Marshal.AllocHGlobal(ovSize);
                    events[i] = Native.CreateEvent(IntPtr.Zero, true, false, null);
                }

                // Start streaming!
                RegW(0xe0, 0x00);
                SetLed(true);
                var sw = Stopwatch.StartNew();

                // Queue all transfers
                for (int i = 0; i < NUM_TRANSFERS; i++)
                {
                    Native.ResetEvent(events[i]);
                    var ov = new Native.OVERLAPPED { hEvent = events[i] };
                    Marshal.StructureToPtr(ov, ovPtrs[i], false);
                    bool ok = Native.WinUsb_ReadIsochPipeAsap(isochHandle, (uint)(i * xferBytes), xferBytes, i > 0, PKTS_PER_XFER, descPtrs[i], ovPtrs[i]);
                    int err = ok ? 0 : Marshal.GetLastWin32Error();
                    if (!ok && err != Native.ERROR_IO_PENDING)
                        Console.WriteLine("Initial ReadIsoch[" + i + "] err=" + err);
                }

                var asm = new FrameAssembler { TargetFrames = 1 };
                byte[] pktCopy = new byte[bytesPerInterval];
                int cur = 0;
                int totalNonEmpty = 0;
                int totalErrPkts = 0;
                int lastErrStatus = 0;

                while (!asm.Complete && sw.ElapsedMilliseconds < 8000)
                {
                    uint wr = Native.WaitForMultipleObjects(1, new IntPtr[] { events[cur] }, false, 1500);
                    if (wr != 0)
                    {
                        Console.WriteLine("Wait timeout on slot " + cur + " (good=" + asm.GoodPackets + " errPkts=" + totalErrPkts + ")");
                        break;
                    }
                    uint xfered;
                    bool gr = Native.WinUsb_GetOverlappedResult(hUsb, ovPtrs[cur], out xfered, false);
                    if (!gr)
                    {
                        Console.WriteLine("GetOverlappedResult[" + cur + "] err=" + Marshal.GetLastWin32Error());
                    }

                    // Parse each microframe packet descriptor
                    uint baseOff = (uint)(cur * xferBytes);
                    for (int p = 0; p < PKTS_PER_XFER && !asm.Complete; p++)
                    {
                        var d = (Native.USBD_ISO_PACKET_DESCRIPTOR)Marshal.PtrToStructure(
                            IntPtr.Add(descPtrs[cur], p * descSize), typeof(Native.USBD_ISO_PACKET_DESCRIPTOR));
                        if (d.Status == 0 && d.Length > 0)
                        {
                            totalNonEmpty++;
                            int copyLen = (int)Math.Min(d.Length, bytesPerInterval);
                            Marshal.Copy(IntPtr.Add(bigBuf, (int)(baseOff + d.Offset)), pktCopy, 0, copyLen);
                            asm.Scan(pktCopy, copyLen);
                        }
                        else if (d.Status != 0)
                        {
                            totalErrPkts++;
                            lastErrStatus = d.Status;
                        }
                    }

                    if (!asm.Complete)
                    {
                        Native.ResetEvent(events[cur]);
                        var ov = new Native.OVERLAPPED { hEvent = events[cur] };
                        Marshal.StructureToPtr(ov, ovPtrs[cur], false);
                        bool ok = Native.WinUsb_ReadIsochPipeAsap(isochHandle, baseOff, xferBytes, true, PKTS_PER_XFER, descPtrs[cur], ovPtrs[cur]);
                        int err = ok ? 0 : Marshal.GetLastWin32Error();
                        if (!ok && err != Native.ERROR_IO_PENDING)
                        {
                            // Retry with ContinueStream=false
                            Native.WinUsb_ReadIsochPipeAsap(isochHandle, baseOff, xferBytes, false, PKTS_PER_XFER, descPtrs[cur], ovPtrs[cur]);
                        }
                    }
                    cur = (cur + 1) % NUM_TRANSFERS;
                }

                sw.Stop();
                Console.WriteLine("Stream ended in " + sw.ElapsedMilliseconds + "ms | nonEmptyPkts=" + totalNonEmpty +
                    " good=" + asm.GoodPackets + " badHdr=" + asm.BadHeaders + " errPkts=" + totalErrPkts +
                    " lastErr=0x" + lastErrStatus.ToString("X8") + " started=" + asm.FramesStarted + " completed=" + asm.FramesCompleted);

                // Stop streaming & clean up
                RegW(0xe0, 0x01);
                SetLed(false);
                RegW(0xe0, 0x00);
                Native.WinUsb_AbortPipe(hUsb, isochPipe);
                Thread.Sleep(50);
                Native.WinUsb_UnregisterIsochBuffer(isochHandle);
                Native.WinUsb_SetCurrentAlternateSetting(hUsb, 0);

                for (int i = 0; i < NUM_TRANSFERS; i++)
                {
                    Native.CloseHandle(events[i]);
                    Marshal.FreeHGlobal(ovPtrs[i]);
                    Marshal.FreeHGlobal(descPtrs[i]);
                }
                Marshal.FreeHGlobal(bigBuf);

                if (asm.CompletedFrame != null)
                {
                    SaveDemosaiced(asm.CompletedFrame, outPng);
                    Console.WriteLine("SAVED NATIVE 5MP PNG: " + outPng);
                }
                else
                {
                    Console.WriteLine("NO COMPLETE FRAME CAPTURED.");
                }
            }
            finally
            {
                Native.WinUsb_Free(hUsb);
                Native.CloseHandle(hDev);
            }
        }
    }
}
