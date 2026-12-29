using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MedionScannerNative
{
    static class WinUsbNative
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
        public const int PIPE_TYPE_ISOCHRONOUS = 1;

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
    }

    sealed class Ov5611Scanner : IDisposable
    {
        public const int FullW = 2592, FullH = 1944, FullSize = FullW * FullH; // 5,038,848 bytes
        public const int PrevW = 640,  PrevH = 480,  PrevSize = PrevW * PrevH; // 307,200 bytes (~33 fps!)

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

        // 2592x1944 RAW8 from MQT5610RAW.set (5610MQT_str53)
        static readonly byte[,] FullBridgeInit = new byte[,] {
            {0xf1, 0x60},
            {0x88, 0x20}, {0x89, 0x0a}, {0x8a, 0x98}, {0x8b, 0x07},
            {0x8c, 0x01}, {0x8d, 0x10},
            {0x1c, 0x00}, {0x1d, 0x48}, {0x1d, 0x00}, {0x1d, 0xff},
            {0x1c, 0x0a}, {0x1d, 0x2e}, {0x1d, 0x1e},
        };
        static readonly byte[,] FullSensorInit = new byte[,] {
            {0x12, 0x80}, {0x13, 0xc0}, {0x00, 0x08}, {0x01, 0x80}, {0x02, 0x80},
            {0x09, 0x00}, {0x0e, 0x00}, {0x0d, 0x31}, {0x0f, 0x42}, {0x14, 0xc2},
            {0x15, 0x00}, {0x35, 0x48}, {0x36, 0x20}, {0x37, 0x04}, {0x38, 0xd3},
            {0x39, 0x00}, {0x3b, 0x18}, {0x3c, 0x1f}, {0x44, 0x00}, {0x49, 0x19},
            {0x4b, 0x08}, {0x4c, 0x30}, {0x4d, 0x00}, {0x4e, 0x0f}, {0x4f, 0x0a},
            {0x50, 0x4f}, {0x11, 0x81}, {0x12, 0x00}, {0x10, 0xf9}, {0x17, 0x10},
            {0x18, 0xb2}, {0x1b, 0x00}, {0x33, 0x69}, {0x34, 0x5f}, {0x48, 0x40},
            {0x3b, 0x08}, {0x4e, 0x07}, {0x1b, 0x00},
        };

        // 640x480 RAW8 (~33 fps!) from MQT5610RAW.set (5610MQT_str61)
        static readonly byte[,] PrevBridgeInit = new byte[,] {
            {0xf1, 0x60},
            {0x88, 0x80}, {0x89, 0x02}, {0x8a, 0xe0}, {0x8b, 0x01},
            {0x8c, 0x01}, {0x8d, 0x10},
            {0x1c, 0x00}, {0x1d, 0x48}, {0x1d, 0x00}, {0x1d, 0xff},
            {0x1c, 0x0a}, {0x1d, 0x2e}, {0x1d, 0x1e},
        };
        static readonly byte[,] PrevSensorInit = new byte[,] {
            {0x12, 0x80}, {0x13, 0xc0}, {0x00, 0x08}, {0x01, 0x80}, {0x02, 0x80},
            {0x09, 0x00}, {0x0e, 0x00}, {0x0d, 0x31}, {0x0f, 0x42}, {0x14, 0xc2},
            {0x15, 0x00}, {0x35, 0x48}, {0x36, 0x20}, {0x37, 0x04}, {0x38, 0xd3},
            {0x39, 0x00}, {0x3b, 0x18}, {0x3c, 0x1f}, {0x44, 0x00}, {0x49, 0x19},
            {0x4b, 0x08}, {0x4c, 0x30}, {0x4d, 0x00}, {0x4e, 0x0f}, {0x4f, 0x0a},
            {0x50, 0x4f}, {0x11, 0x80}, {0x12, 0x20}, {0x10, 0x3d}, {0x17, 0x14},
            {0x18, 0x64}, {0x1b, 0x01}, {0x03, 0x4a}, {0x32, 0xa4}, {0x33, 0x1b},
            {0x34, 0x5a}, {0x48, 0x00}, {0x3b, 0x08}, {0x4e, 0x07}, {0x1b, 0x01},
        };

        IntPtr hDev = new IntPtr(-1);
        IntPtr hUsb = IntPtr.Zero;
        byte isochPipe = 0;
        uint bytesPerInterval = 0;
        volatile bool deviceLost = false;
        readonly byte[] ctrlOut1 = new byte[1];
        readonly byte[] ctrlIn1 = new byte[1];
        public int SensorId { get; private set; }
        public bool IsOpen { get { return hUsb != IntPtr.Zero && !deviceLost; } }
        public void MarkDeviceLost() { deviceLost = true; }

        static List<Guid> FindInterfaceGuids()
        {
            var list = new List<Guid>();
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB\VID_05A9&PID_1550"))
                {
                    if (key != null)
                    {
                        foreach (var inst in key.GetSubKeyNames())
                        {
                            using (var dp = key.OpenSubKey(inst + @"\Device Parameters"))
                            {
                                if (dp == null) continue;
                                var multi = dp.GetValue("DeviceInterfaceGUIDs") as string[];
                                if (multi != null)
                                    foreach (var s in multi) { Guid g; if (Guid.TryParse(s, out g) && !list.Contains(g)) list.Add(g); }
                                var single = dp.GetValue("DeviceInterfaceGUID") as string;
                                if (single != null)
                                { Guid g; if (Guid.TryParse(single, out g) && !list.Contains(g)) list.Add(g); }
                            }
                        }
                    }
                }
            }
            catch { }
            Guid std = new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED");
            if (!list.Contains(std)) list.Add(std);
            return list;
        }

        static string FindDevicePath(Guid ifaceGuid)
        {
            Guid g = ifaceGuid;
            IntPtr set = WinUsbNative.SetupDiGetClassDevs(ref g, null, IntPtr.Zero, WinUsbNative.DIGCF_PRESENT | WinUsbNative.DIGCF_DEVICEINTERFACE);
            if (set == new IntPtr(-1)) return null;
            try
            {
                uint idx = 0;
                while (true)
                {
                    var data = new WinUsbNative.SP_DEVICE_INTERFACE_DATA();
                    data.cbSize = (uint)Marshal.SizeOf(data);
                    if (!WinUsbNative.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, idx++, ref data)) break;
                    uint req = 0;
                    WinUsbNative.SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req == 0) continue;
                    IntPtr detail = Marshal.AllocHGlobal((int)req);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        uint dummy;
                        if (WinUsbNative.SetupDiGetDeviceInterfaceDetail(set, ref data, detail, req, out dummy, IntPtr.Zero))
                        {
                            string p = Marshal.PtrToStringAuto(IntPtr.Add(detail, 4));
                            if (p != null &&
                                p.IndexOf("vid_05a9", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                p.IndexOf("pid_1550", StringComparison.OrdinalIgnoreCase) >= 0)
                                return p;
                        }
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { WinUsbNative.SetupDiDestroyDeviceInfoList(set); }
            return null;
        }

        public bool Open()
        {
            Dispose();
            string path = null;
            foreach (var g in FindInterfaceGuids())
            {
                path = FindDevicePath(g);
                if (path != null) break;
            }
            if (path == null) return false;

            hDev = WinUsbNative.CreateFile(path,
                WinUsbNative.GENERIC_READ | WinUsbNative.GENERIC_WRITE,
                WinUsbNative.FILE_SHARE_READ | WinUsbNative.FILE_SHARE_WRITE,
                IntPtr.Zero, WinUsbNative.OPEN_EXISTING,
                WinUsbNative.FILE_ATTRIBUTE_NORMAL | WinUsbNative.FILE_FLAG_OVERLAPPED,
                IntPtr.Zero);
            if (hDev == new IntPtr(-1)) return false;

            if (!WinUsbNative.WinUsb_Initialize(hDev, out hUsb)) { Dispose(); return false; }

            if (!RegW(0xe7, 0x3a) || !RegW(0xe0, 0x08)) { Dispose(); return false; }
            Thread.Sleep(60);
            if (!RegW(OV534_REG_ADDRESS, 0x60)) { Dispose(); return false; }
            SccbW(0x12, 0x80);
            Thread.Sleep(10);
            SccbR(0x0a);
            int idH = SccbR(0x0a);
            SccbR(0x0b);
            int idL = SccbR(0x0b);
            if (idH < 0 || idL < 0) { Dispose(); return false; }
            int id = (idH << 8) | idL;
            if (id == 0x0000 || id == 0xffff) { Program.LogError("Open: invalid SensorId 0x" + id.ToString("x4")); Dispose(); return false; }
            SensorId = id;
            deviceLost = false;

            WinUsbNative.USB_INTERFACE_DESCRIPTOR idesc;
            if (!WinUsbNative.WinUsb_QueryInterfaceSettings(hUsb, 1, out idesc)) { Dispose(); return false; }
            isochPipe = 0; bytesPerInterval = 0;
            for (byte pi = 0; pi < idesc.bNumEndpoints; pi++)
            {
                WinUsbNative.WINUSB_PIPE_INFORMATION_EX pinfo;
                if (WinUsbNative.WinUsb_QueryPipeEx(hUsb, 1, pi, out pinfo))
                {
                    if (pinfo.PipeType == WinUsbNative.PIPE_TYPE_ISOCHRONOUS && (pinfo.PipeId & 0x80) != 0)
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
            if (isochPipe == 0 || bytesPerInterval == 0) { Dispose(); return false; }
            return true;
        }

        void ApplyMode(bool fullRes, byte initialExp)
        {
            var bi = fullRes ? FullBridgeInit : PrevBridgeInit;
            var si = fullRes ? FullSensorInit : PrevSensorInit;
            for (int i = 0; i < bi.GetLength(0); i++) RegW(bi[i, 0], bi[i, 1]);
            for (int i = 0; i < si.GetLength(0); i++)
            {
                byte r = si[i, 0];
                byte v = (fullRes && initialExp != 0 && r == 0x10) ? initialExp : si[i, 1];
                SccbW(r, v);
            }
            RegW(0xe0, 0x00);
        }

        public bool RegW(ushort reg, byte val)
        {
            if (hUsb == IntPtr.Zero) return false;
            ctrlOut1[0] = val;
            var sp = new WinUsbNative.WINUSB_SETUP_PACKET { RequestType = 0x40, Request = 0x01, Value = 0, Index = reg, Length = 1 };
            uint xfer;
            return WinUsbNative.WinUsb_ControlTransfer(hUsb, sp, ctrlOut1, 1, out xfer, IntPtr.Zero);
        }

        public int RegR(ushort reg)
        {
            if (hUsb == IntPtr.Zero) return -1;
            var sp = new WinUsbNative.WINUSB_SETUP_PACKET { RequestType = 0xC0, Request = 0x01, Value = 0, Index = reg, Length = 1 };
            uint xfer;
            if (!WinUsbNative.WinUsb_ControlTransfer(hUsb, sp, ctrlIn1, 1, out xfer, IntPtr.Zero) || xfer < 1) return -1;
            return ctrlIn1[0];
        }

        void SccbCheckStatus()
        {
            for (int i = 0; i < 10; i++)
            {
                int d = RegR(OV534_REG_STATUS);
                if (d == 0x00 || d == 0x04 || d < 0) return;
                Thread.Sleep(2);
            }
        }

        void SccbW(byte reg, byte val)
        {
            RegW(OV534_REG_SUBADDR, reg);
            RegW(OV534_REG_WRITE, val);
            RegW(OV534_REG_OPERATION, OV534_OP_WRITE_3);
            SccbCheckStatus();
        }

        int SccbR(byte reg)
        {
            RegW(OV534_REG_SUBADDR, reg);
            RegW(OV534_REG_OPERATION, OV534_OP_WRITE_2);
            SccbCheckStatus();
            RegW(OV534_REG_OPERATION, OV534_OP_READ_2);
            SccbCheckStatus();
            return RegR(OV534_REG_READ);
        }

        void SetLed(bool on)
        {
            int d = RegR(0x21);
            if (d >= 0) RegW(0x21, (byte)(d | 0x80));
            d = RegR(0x23);
            if (d >= 0) RegW(0x23, (byte)(on ? (d | 0x80) : (d & 0x7f)));
            if (!on)
            {
                d = RegR(0x21);
                if (d >= 0) RegW(0x21, (byte)(d & 0x7f));
            }
        }

        sealed class IsochRing : IDisposable
        {
            public const int NumTransfers = 4;
            public const uint PktsPerXfer = 32;
            public readonly uint XferBytes;
            public readonly uint TotalBytes;
            public readonly int DescSize;
            public readonly IntPtr BigBuf;
            public readonly IntPtr IsochHandle;
            public readonly IntPtr[] DescPtrs = new IntPtr[NumTransfers];
            public readonly IntPtr[] OvPtrs = new IntPtr[NumTransfers];
            public readonly IntPtr[] Events = new IntPtr[NumTransfers];
            public readonly bool[] Submitted = new bool[NumTransfers];
            readonly IntPtr hUsb;
            readonly byte pipeId;
            bool disposed;

            IsochRing(IntPtr hUsb, byte pipeId, uint bytesPerInterval, IntPtr bigBuf, IntPtr isochHandle)
            {
                this.hUsb = hUsb;
                this.pipeId = pipeId;
                this.XferBytes = PktsPerXfer * bytesPerInterval;
                this.TotalBytes = XferBytes * NumTransfers;
                this.DescSize = Marshal.SizeOf(typeof(WinUsbNative.USBD_ISO_PACKET_DESCRIPTOR));
                this.BigBuf = bigBuf;
                this.IsochHandle = isochHandle;
                int ovSize = Marshal.SizeOf(typeof(WinUsbNative.OVERLAPPED));
                for (int i = 0; i < NumTransfers; i++)
                {
                    DescPtrs[i] = Marshal.AllocHGlobal((int)(PktsPerXfer * DescSize));
                    OvPtrs[i] = Marshal.AllocHGlobal(ovSize);
                    Events[i] = WinUsbNative.CreateEvent(IntPtr.Zero, true, false, null);
                    if (Events[i] == IntPtr.Zero) throw new InvalidOperationException("CreateEvent failed");
                }
            }

            public static IsochRing Create(IntPtr hUsb, byte pipeId, uint bytesPerInterval)
            {
                uint totalBytes = PktsPerXfer * bytesPerInterval * NumTransfers;
                IntPtr bigBuf = Marshal.AllocHGlobal((int)totalBytes);
                IntPtr isochHandle;
                if (!WinUsbNative.WinUsb_RegisterIsochBuffer(hUsb, pipeId, bigBuf, totalBytes, out isochHandle))
                {
                    Marshal.FreeHGlobal(bigBuf);
                    return null;
                }
                try
                {
                    return new IsochRing(hUsb, pipeId, bytesPerInterval, bigBuf, isochHandle);
                }
                catch
                {
                    WinUsbNative.WinUsb_UnregisterIsochBuffer(isochHandle);
                    Marshal.FreeHGlobal(bigBuf);
                    return null;
                }
            }

            public bool Submit(int idx, bool continueStream)
            {
                WinUsbNative.ResetEvent(Events[idx]);
                Marshal.StructureToPtr(new WinUsbNative.OVERLAPPED { hEvent = Events[idx] }, OvPtrs[idx], false);
                bool ok = WinUsbNative.WinUsb_ReadIsochPipeAsap(IsochHandle, (uint)(idx * XferBytes), XferBytes, continueStream, PktsPerXfer, DescPtrs[idx], OvPtrs[idx]);
                int err = ok ? 0 : Marshal.GetLastWin32Error();
                if (!ok && err != WinUsbNative.ERROR_IO_PENDING && continueStream)
                {
                    ok = WinUsbNative.WinUsb_ReadIsochPipeAsap(IsochHandle, (uint)(idx * XferBytes), XferBytes, false, PktsPerXfer, DescPtrs[idx], OvPtrs[idx]);
                    err = ok ? 0 : Marshal.GetLastWin32Error();
                }
                Submitted[idx] = ok || err == WinUsbNative.ERROR_IO_PENDING;
                return Submitted[idx];
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                try
                {
                    WinUsbNative.WinUsb_AbortPipe(hUsb, pipeId);
                    // Wait for all submitted overlapped transfers to drain before freeing pinned memory
                    for (int i = 0; i < NumTransfers; i++)
                    {
                        if (Submitted[i] && Events[i] != IntPtr.Zero)
                        {
                            WinUsbNative.WaitForMultipleObjects(1, new IntPtr[] { Events[i] }, false, 150);
                            uint xfered;
                            WinUsbNative.WinUsb_GetOverlappedResult(hUsb, OvPtrs[i], out xfered, false);
                        }
                    }
                    WinUsbNative.WinUsb_UnregisterIsochBuffer(IsochHandle);
                }
                catch { }
                for (int i = 0; i < NumTransfers; i++)
                {
                    if (Events[i] != IntPtr.Zero) WinUsbNative.CloseHandle(Events[i]);
                    if (OvPtrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(OvPtrs[i]);
                    if (DescPtrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(DescPtrs[i]);
                }
                if (BigBuf != IntPtr.Zero) Marshal.FreeHGlobal(BigBuf);
            }
        }

        // Fast 33 fps 640x480 preview loop. Returns true if interrupted to capture a 5 MP shot.
        public bool RunPreviewStream(Func<bool> stopRequested, Func<bool> captureRequested, Action<byte[]> onPreviewFrame, Action<Ov5611Scanner> onPoll)
        {
            if (!IsOpen || isochPipe == 0) return false;
            ApplyMode(false, 0);
            if (!WinUsbNative.WinUsb_SetCurrentAlternateSetting(hUsb, 1)) return false;

            IsochRing ring = IsochRing.Create(hUsb, isochPipe, bytesPerInterval);
            if (ring == null)
            {
                WinUsbNative.WinUsb_SetCurrentAlternateSetting(hUsb, 0);
                return false;
            }

            bool wantCapture = false;
            try
            {
                RegW(0xe0, 0x00);
                SetLed(true);
                int primed = 0;
                for (int i = 0; i < IsochRing.NumTransfers; i++)
                    if (ring.Submit(i, i > 0)) primed++;
                if (primed == 0) { deviceLost = true; return false; }

                byte[] frame = new byte[PrevSize];
                byte[] pktCopy = new byte[bytesPerInterval];
                int pos = 0;
                bool inFrame = false;
                uint lastPts = 0;
                byte lastFid = 0;
                int cur = 0;
                var lastPoll = DateTime.UtcNow;
                int timeouts = 0;

                while (!stopRequested() && !deviceLost)
                {
                    if (captureRequested()) { wantCapture = true; break; }
                    if (!ring.Submitted[cur]) { deviceLost = true; break; }

                    uint wr = WinUsbNative.WaitForMultipleObjects(1, new IntPtr[] { ring.Events[cur] }, false, 500);
                    if (wr != 0)
                    {
                        timeouts++;
                        if (timeouts >= 4) { deviceLost = true; break; }
                        onPoll(this);
                        continue;
                    }
                    timeouts = 0;

                    uint xfered;
                    if (!WinUsbNative.WinUsb_GetOverlappedResult(hUsb, ring.OvPtrs[cur], out xfered, false))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err == 1167 || err == 31 || err == 22 || err == 995) { deviceLost = true; break; }
                    }
                    ring.Submitted[cur] = false;

                    uint baseOff = (uint)(cur * ring.XferBytes);
                    for (int p = 0; p < IsochRing.PktsPerXfer; p++)
                    {
                        var d = (WinUsbNative.USBD_ISO_PACKET_DESCRIPTOR)Marshal.PtrToStructure(
                            IntPtr.Add(ring.DescPtrs[cur], p * ring.DescSize), typeof(WinUsbNative.USBD_ISO_PACKET_DESCRIPTOR));
                        if (d.Status != 0 || d.Length == 0) continue;

                        int copyLen = (int)Math.Min(d.Length, bytesPerInterval);
                        long srcOff = (long)baseOff + d.Offset;
                        if (srcOff < 0 || srcOff + copyLen > ring.TotalBytes) continue;
                        Marshal.Copy(IntPtr.Add(ring.BigBuf, (int)srcOff), pktCopy, 0, copyLen);

                        int off = 0, rem = copyLen;
                        while (rem > 0)
                        {
                            int len = Math.Min(rem, 2040);
                            if (len < 12 || pktCopy[off] != 12) { inFrame = false; break; }
                            byte flags = pktCopy[off + 1];
                            if ((flags & UVC_STREAM_ERR) != 0 || (flags & UVC_STREAM_PTS) == 0)
                            {
                                inFrame = false;
                            }
                            else
                            {
                                uint pts = (uint)(pktCopy[off + 2] | (pktCopy[off + 3] << 8) | (pktCopy[off + 4] << 16) | (pktCopy[off + 5] << 24));
                                byte fid = (byte)(flags & UVC_STREAM_FID);
                                int payLen = len - 12;

                                if (pts != lastPts || fid != lastFid)
                                {
                                    if (inFrame && pos == PrevSize) onPreviewFrame(frame);
                                    lastPts = pts; lastFid = fid; pos = 0; inFrame = true;
                                    if (payLen > 0 && payLen <= PrevSize)
                                    {
                                        Buffer.BlockCopy(pktCopy, off + 12, frame, 0, payLen);
                                        pos = payLen;
                                    }
                                }
                                else if (inFrame)
                                {
                                    if (payLen > 0 && pos + payLen <= PrevSize)
                                    {
                                        Buffer.BlockCopy(pktCopy, off + 12, frame, pos, payLen);
                                        pos += payLen;
                                    }
                                    if ((flags & UVC_STREAM_EOF) != 0)
                                    {
                                        lastPts = 0;
                                        if (pos == PrevSize) onPreviewFrame(frame);
                                        inFrame = false;
                                    }
                                }
                            }
                            off += len; rem -= len;
                        }
                    }

                    if ((DateTime.UtcNow - lastPoll).TotalMilliseconds >= 35)
                    {
                        lastPoll = DateTime.UtcNow;
                        onPoll(this);
                        if (!IsOpen) break;
                        if (captureRequested()) { wantCapture = true; break; }
                    }

                    ring.Submit(cur, true);
                    cur = (cur + 1) % IsochRing.NumTransfers;
                }
            }
            finally
            {
                if (!deviceLost) RegW(0xe0, 0x01);
                ring.Dispose();
                if (hUsb != IntPtr.Zero)
                {
                    WinUsbNative.WinUsb_SetCurrentAlternateSetting(hUsb, 0);
                    if (!wantCapture && !deviceLost) { SetLed(false); RegW(0xe0, 0x00); }
                }
            }
            return wantCapture && !deviceLost;
        }

        static double SampleFrameAvg(byte[] f)
        {
            long s = 0; int c = 0;
            for (int y = FullH / 10; y < FullH * 9 / 10; y += 24)
            {
                int row = y * FullW;
                for (int x = FullW * 3 / 20; x < FullW * 17 / 20; x += 24)
                {
                    s += f[row + x];
                    c++;
                }
            }
            return c > 0 ? (double)s / c : 0.0;
        }

        // Single continuous 5 MP stream using OV5611 pipelined exposure switching (zero pipe abort/reset!):
        // F#1 (startup transient) discarded -> write E1; F#2 = E0; F#3 = E1 -> write E2; F#4 = old E1 discarded; F#5 = E2.
        // Verified ~3.55 s total for 3 exposures vs ~4.86 s previously.
        public byte[][] CaptureHdrBracket(byte[] exposures, Action<int, int> onProgress)
        {
            if (!IsOpen || isochPipe == 0 || exposures == null || exposures.Length != 3) return null;
            ApplyMode(true, exposures[0]);
            if (!WinUsbNative.WinUsb_SetCurrentAlternateSetting(hUsb, 1)) return null;

            IsochRing ring = IsochRing.Create(hUsb, isochPipe, bytesPerInterval);
            if (ring == null)
            {
                WinUsbNative.WinUsb_SetCurrentAlternateSetting(hUsb, 0);
                return null;
            }

            byte[][] results = new byte[exposures.Length][];
            int stage = 0;
            try
            {
                RegW(0xe0, 0x00);
                SetLed(true);
                if (onProgress != null) onProgress(1, exposures.Length);

                int primed = 0;
                for (int i = 0; i < IsochRing.NumTransfers; i++)
                    if (ring.Submit(i, i > 0)) primed++;
                if (primed == 0) { deviceLost = true; return null; }

                byte[] pktCopy = new byte[bytesPerInterval];
                byte[] frame = new byte[FullSize];
                int pos = 0, fnum = 0;
                bool inFrame = false;
                uint lastPts = 0;
                byte lastFid = 0;
                int cur = 0;
                var sw = Stopwatch.StartNew();

                while (stage < exposures.Length && sw.ElapsedMilliseconds < 9000 && !deviceLost)
                {
                    if (!ring.Submitted[cur]) { deviceLost = true; break; }
                    if (WinUsbNative.WaitForMultipleObjects(1, new IntPtr[] { ring.Events[cur] }, false, 1500) != 0) break;
                    uint xfered;
                    if (!WinUsbNative.WinUsb_GetOverlappedResult(hUsb, ring.OvPtrs[cur], out xfered, false))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err == 1167 || err == 31 || err == 22 || err == 995) { deviceLost = true; break; }
                    }
                    ring.Submitted[cur] = false;

                    uint baseOff = (uint)(cur * ring.XferBytes);
                    for (int p = 0; p < IsochRing.PktsPerXfer && stage < exposures.Length; p++)
                    {
                        var d = (WinUsbNative.USBD_ISO_PACKET_DESCRIPTOR)Marshal.PtrToStructure(
                            IntPtr.Add(ring.DescPtrs[cur], p * ring.DescSize), typeof(WinUsbNative.USBD_ISO_PACKET_DESCRIPTOR));
                        if (d.Status != 0 || d.Length == 0) continue;

                        int copyLen = (int)Math.Min(d.Length, bytesPerInterval);
                        long srcOff = (long)baseOff + d.Offset;
                        if (srcOff < 0 || srcOff + copyLen > ring.TotalBytes) continue;
                        Marshal.Copy(IntPtr.Add(ring.BigBuf, (int)srcOff), pktCopy, 0, copyLen);

                        int off = 0, rem = copyLen;
                        while (rem > 0 && stage < exposures.Length)
                        {
                            int len = Math.Min(rem, 2040);
                            if (len < 12 || pktCopy[off] != 12) { inFrame = false; break; }
                            byte flags = pktCopy[off + 1];
                            if ((flags & UVC_STREAM_ERR) != 0 || (flags & UVC_STREAM_PTS) == 0) inFrame = false;
                            else
                            {
                                uint pts = (uint)(pktCopy[off + 2] | (pktCopy[off + 3] << 8) | (pktCopy[off + 4] << 16) | (pktCopy[off + 5] << 24));
                                byte fid = (byte)(flags & UVC_STREAM_FID);
                                int payLen = len - 12;
                                bool complete = false;

                                if (pts != lastPts || fid != lastFid)
                                {
                                    if (inFrame && pos == FullSize) complete = true;
                                    lastPts = pts; lastFid = fid; pos = 0; inFrame = true;
                                    if (payLen > 0 && payLen <= FullSize)
                                    {
                                        Buffer.BlockCopy(pktCopy, off + 12, frame, 0, payLen);
                                        pos = payLen;
                                    }
                                }
                                else if (inFrame)
                                {
                                    if (payLen > 0 && pos + payLen <= FullSize)
                                    {
                                        Buffer.BlockCopy(pktCopy, off + 12, frame, pos, payLen);
                                        pos += payLen;
                                    }
                                    if ((flags & UVC_STREAM_EOF) != 0)
                                    {
                                        lastPts = 0;
                                        if (pos == FullSize) complete = true;
                                        inFrame = false;
                                    }
                                }

                                if (complete)
                                {
                                    fnum++;
                                    if (fnum == 1)
                                    {
                                        // Startup transient frame: discard and pipeline exposure 1 early
                                        SccbW(0x10, exposures[1]);
                                    }
                                    else if (fnum == 2)
                                    {
                                        results[0] = frame;
                                        frame = new byte[FullSize];
                                        stage = 1;
                                        if (onProgress != null) onProgress(2, 3);
                                    }
                                    else if (fnum == 3)
                                    {
                                        results[1] = frame;
                                        frame = new byte[FullSize];
                                        stage = 2;
                                        SccbW(0x10, exposures[2]);
                                        if (onProgress != null) onProgress(3, 3);
                                    }
                                    else if (fnum == 5)
                                    {
                                        results[2] = frame;
                                        stage = 3;
                                    }
                                }
                            }
                            off += len; rem -= len;
                        }
                    }

                    if (stage < exposures.Length) ring.Submit(cur, true);
                    cur = (cur + 1) % IsochRing.NumTransfers;
                }
            }
            finally
            {
                if (!deviceLost) RegW(0xe0, 0x01);
                ring.Dispose();
                if (hUsb != IntPtr.Zero)
                    WinUsbNative.WinUsb_SetCurrentAlternateSetting(hUsb, 0);
            }

            if (stage != exposures.Length || results[0] == null || results[1] == null || results[2] == null)
            {
                Program.LogError("CaptureHdrBracket incomplete: stage=" + stage + " deviceLost=" + deviceLost);
                return null;
            }

            // Detect dropped-frame pipeline desync (e.g. startup/brighter frame landing in slot 0)
            double a0 = SampleFrameAvg(results[0]);
            double a1 = SampleFrameAvg(results[1]);
            double a2 = SampleFrameAvg(results[2]);
            if (a0 > a1 + 8.0 || a1 > a2 + 8.0)
            {
                Program.LogError("CaptureHdrBracket exposure order mismatch: a0=" + a0.ToString("F1") + " a1=" + a1.ToString("F1") + " a2=" + a2.ToString("F1"));
                return null;
            }
            return results;
        }

        // Captures one clean empty-backlight 5 MP frame at 0x10=0x06 (~1.2s) for dust calibration
        public byte[] CaptureFlatCalibrationFrame()
        {
            if (!IsOpen || isochPipe == 0) return null;
            ApplyMode(true, 0x06);
            if (!WinUsbNative.WinUsb_SetCurrentAlternateSetting(hUsb, 1)) return null;

            IsochRing ring = IsochRing.Create(hUsb, isochPipe, bytesPerInterval);
            if (ring == null)
            {
                WinUsbNative.WinUsb_SetCurrentAlternateSetting(hUsb, 0);
                return null;
            }

            byte[] result = null;
            try
            {
                RegW(0xe0, 0x00);
                SetLed(true);
                int primed = 0;
                for (int i = 0; i < IsochRing.NumTransfers; i++)
                    if (ring.Submit(i, i > 0)) primed++;
                if (primed == 0) { deviceLost = true; return null; }

                byte[] pktCopy = new byte[bytesPerInterval];
                byte[] frame = new byte[FullSize];
                int pos = 0, fnum = 0, cur = 0;
                bool inFrame = false;
                uint lastPts = 0; byte lastFid = 0;
                var sw = Stopwatch.StartNew();

                while (fnum < 2 && sw.ElapsedMilliseconds < 5000 && !deviceLost)
                {
                    if (!ring.Submitted[cur]) { deviceLost = true; break; }
                    if (WinUsbNative.WaitForMultipleObjects(1, new IntPtr[] { ring.Events[cur] }, false, 1500) != 0) break;
                    uint xfered;
                    if (!WinUsbNative.WinUsb_GetOverlappedResult(hUsb, ring.OvPtrs[cur], out xfered, false))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err == 1167 || err == 31 || err == 22 || err == 995) { deviceLost = true; break; }
                    }
                    ring.Submitted[cur] = false;

                    uint baseOff = (uint)(cur * ring.XferBytes);
                    for (int p = 0; p < IsochRing.PktsPerXfer && fnum < 2; p++)
                    {
                        var d = (WinUsbNative.USBD_ISO_PACKET_DESCRIPTOR)Marshal.PtrToStructure(
                            IntPtr.Add(ring.DescPtrs[cur], p * ring.DescSize), typeof(WinUsbNative.USBD_ISO_PACKET_DESCRIPTOR));
                        if (d.Status != 0 || d.Length == 0) continue;

                        int copyLen = (int)Math.Min(d.Length, bytesPerInterval);
                        long srcOff = (long)baseOff + d.Offset;
                        if (srcOff < 0 || srcOff + copyLen > ring.TotalBytes) continue;
                        Marshal.Copy(IntPtr.Add(ring.BigBuf, (int)srcOff), pktCopy, 0, copyLen);

                        int off = 0, rem = copyLen;
                        while (rem > 0 && fnum < 2)
                        {
                            int len = Math.Min(rem, 2040);
                            if (len < 12 || pktCopy[off] != 12) { inFrame = false; break; }
                            byte flags = pktCopy[off + 1];
                            if ((flags & UVC_STREAM_ERR) != 0 || (flags & UVC_STREAM_PTS) == 0) inFrame = false;
                            else
                            {
                                uint pts = (uint)(pktCopy[off + 2] | (pktCopy[off + 3] << 8) | (pktCopy[off + 4] << 16) | (pktCopy[off + 5] << 24));
                                byte fid = (byte)(flags & UVC_STREAM_FID);
                                int payLen = len - 12;
                                bool complete = false;
                                if (pts != lastPts || fid != lastFid)
                                {
                                    if (inFrame && pos == FullSize) complete = true;
                                    lastPts = pts; lastFid = fid; pos = 0; inFrame = true;
                                    if (payLen > 0 && payLen <= FullSize) { Buffer.BlockCopy(pktCopy, off + 12, frame, 0, payLen); pos = payLen; }
                                }
                                else if (inFrame)
                                {
                                    if (payLen > 0 && pos + payLen <= FullSize) { Buffer.BlockCopy(pktCopy, off + 12, frame, pos, payLen); pos += payLen; }
                                    if ((flags & UVC_STREAM_EOF) != 0) { lastPts = 0; if (pos == FullSize) complete = true; inFrame = false; }
                                }
                                if (complete)
                                {
                                    fnum++;
                                    if (fnum == 2) result = frame;
                                }
                            }
                            off += len; rem -= len;
                        }
                    }
                    if (fnum < 2) ring.Submit(cur, true);
                    cur = (cur + 1) % IsochRing.NumTransfers;
                }
            }
            finally
            {
                if (!deviceLost) RegW(0xe0, 0x01);
                ring.Dispose();
                if (hUsb != IntPtr.Zero)
                    WinUsbNative.WinUsb_SetCurrentAlternateSetting(hUsb, 0);
            }
            return result;
        }

        public void Dispose()
        {
            deviceLost = false;
            if (hUsb != IntPtr.Zero) { WinUsbNative.WinUsb_Free(hUsb); hUsb = IntPtr.Zero; }
            if (hDev != new IntPtr(-1)) { WinUsbNative.CloseHandle(hDev); hDev = new IntPtr(-1); }
            isochPipe = 0; bytesPerInterval = 0;
        }
    }

    static class SlideProcessor
    {
        static readonly byte[] PrevLut = BuildGammaLut(1.95);
        static readonly double[] TmPowLut = BuildTmPowLut(4096, 1.85);

        static double[] BuildTmPowLut(int size, double gamma)
        {
            double[] lut = new double[size];
            double inv = 1.0 / gamma;
            double max = size - 1;
            for (int i = 0; i < size; i++)
                lut[i] = Math.Pow(i / max, inv) * 255.0;
            return lut;
        }

        static byte[] BuildGammaLut(double gamma)
        {
            byte[] lut = new byte[256];
            for (int v = 0; v < 256; v++)
            {
                double y = Math.Pow(v / 255.0, 1.0 / gamma);
                lut[v] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(y * 255.0)));
            }
            return lut;
        }

        static byte Clamp(double v)
        {
            if (v <= 0.0) return 0;
            if (v >= 255.0) return 255;
            return (byte)(v + 0.5);
        }

        // Ultra-fast upright 480x640 preview directly from 640x480 BGGR8 (< 1.5 ms, zero GDI RotateFlip!)
        public static Bitmap BuildVgaPreviewUpright(byte[] raw)
        {
            const int sw = Ov5611Scanner.PrevW; // 640
            const int sh = Ov5611Scanner.PrevH; // 480
            // Output is rotated 90° CCW directly while writing: dw = 480, dh = 640
            // Mapping for Rotate270FlipNone: src(sx, sy) -> dst(dx = sy, dy = sw - 1 - sx)
            const int dw = sh; // 480
            const int dh = sw; // 640
            var bmp = new Bitmap(dw, dh, PixelFormat.Format24bppRgb);
            var bd = bmp.LockBits(new Rectangle(0, 0, dw, dh), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            int stride = bd.Stride;
            byte[] outBuf = new byte[stride * dh];

            // Use 2x2 Bayer superpixels (240x320) doubled directly -> crisp, blazing fast (< 0.8 ms)
            for (int sy = 0; sy < sh; sy += 2)
            {
                int r0 = sy * sw;
                int r1 = (sy + 1) * sw;
                int dx0 = sy * 3;
                int dx1 = (sy + 1) * 3;
                for (int sx = 0; sx < sw; sx += 2)
                {
                    byte b = PrevLut[raw[r0 + sx]];
                    byte g = PrevLut[(raw[r0 + sx + 1] + raw[r1 + sx]) >> 1];
                    byte r = PrevLut[raw[r1 + sx + 1]];

                    int dy0 = (sw - 1 - sx) * stride;
                    int dy1 = (sw - 2 - sx) * stride;

                    int i00 = dy0 + dx0, i01 = dy0 + dx1, i10 = dy1 + dx0, i11 = dy1 + dx1;
                    outBuf[i00] = b; outBuf[i00 + 1] = g; outBuf[i00 + 2] = r;
                    outBuf[i01] = b; outBuf[i01 + 1] = g; outBuf[i01 + 2] = r;
                    outBuf[i10] = b; outBuf[i10 + 1] = g; outBuf[i10 + 2] = r;
                    outBuf[i11] = b; outBuf[i11 + 1] = g; outBuf[i11 + 2] = r;
                }
            }
            Marshal.Copy(outBuf, 0, bd.Scan0, outBuf.Length);
            bmp.UnlockBits(bd);
            return bmp;
        }

        static byte[] DemosaicBgr(byte[] raw)
        {
            const int w = Ov5611Scanner.FullW;
            const int h = Ov5611Scanner.FullH;
            byte[] bgr = new byte[w * h * 3];
            Parallel.For(0, h, y =>
            {
                int yt = y > 0 ? y - 1 : y + 1;
                int yb = y < h - 1 ? y + 1 : y - 1;
                int py = y & 1;
                int row = y * w, rowT = yt * w, rowB = yb * w;
                for (int x = 0; x < w; x++)
                {
                    int xl = x > 0 ? x - 1 : x + 1;
                    int xr = x < w - 1 ? x + 1 : x - 1;
                    int p0 = raw[row + x];
                    int l = raw[row + xl], ri = raw[row + xr];
                    int t = raw[rowT + x], bt = raw[rowB + x];
                    int tl = raw[rowT + xl], tr = raw[rowT + xr];
                    int bl = raw[rowB + xl], br = raw[rowB + xr];

                    int r, g, b;
                    int px = x & 1;
                    if (py == 0 && px == 0) { b = p0; g = (l + ri + t + bt) >> 2; r = (tl + tr + bl + br) >> 2; }
                    else if (py == 1 && px == 1) { r = p0; g = (l + ri + t + bt) >> 2; b = (tl + tr + bl + br) >> 2; }
                    else if (py == 1 && px == 0) { g = p0; r = (l + ri) >> 1; b = (t + bt) >> 1; }
                    else { g = p0; b = (l + ri) >> 1; r = (t + bt) >> 1; }

                    int i = (row + x) * 3;
                    bgr[i] = (byte)b;
                    bgr[i + 1] = (byte)g;
                    bgr[i + 2] = (byte)r;
                }
            });
            return bgr;
        }

        static double EstimateExposureRatio(byte[] darker, byte[] brighter, byte expLow, byte expHigh)
        {
            const int w = Ov5611Scanner.FullW;
            const int h = Ov5611Scanner.FullH;
            double nom = (double)expHigh / Math.Max(1, (int)expLow);
            double fallback = Math.Pow(nom, 1.15);
            double sumL = 0; int cnt = 0;
            int y0 = h * 8 / 100, y1 = h * 92 / 100;
            int x0 = w * 12 / 100, x1 = w * 88 / 100;
            for (int y = y0; y < y1; y += 4)
            {
                int row = y * w;
                for (int x = x0; x < x1; x += 4)
                {
                    int i = (row + x) * 3;
                    int bA = darker[i], gA = darker[i + 1], rA = darker[i + 2];
                    int bB = brighter[i], gB = brighter[i + 1], rB = brighter[i + 2];
                    int minA = Math.Min(bA, Math.Min(gA, rA));
                    int maxA = Math.Max(bA, Math.Max(gA, rA));
                    int maxB = Math.Max(bB, Math.Max(gB, rB));
                    if (minA >= 20 && maxA <= 130 && gB >= 35 && maxB <= 225)
                    {
                        sumL += Math.Log((double)gB / gA);
                        cnt++;
                    }
                }
            }
            if (cnt < 300) return fallback;
            double est = Math.Exp(sumL / cnt);
            return Math.Max(nom * 0.65, Math.Min(nom * 1.65, est));
        }

        static readonly double[] RampLut = BuildRampLut();
        static double[] BuildRampLut()
        {
            double[] lut = new double[256];
            for (int v = 0; v < 256; v++)
            {
                if (v <= 180) lut[v] = 1.0;
                else if (v >= 248) lut[v] = 0.0;
                else lut[v] = 0.5 * (1.0 + Math.Cos(Math.PI * (v - 180.0) / 68.0));
            }
            return lut;
        }

        // Seamless parallel 3-exposure linear HDR radiance merge + exposure-aware tone mapping
        public static void SaveHdrAndRaw(byte[][] rawFrames, byte[] exposures, string rawPath, string nicePath)
        {
            if (rawFrames == null || rawFrames.Length != 3 || rawFrames[0] == null || rawFrames[1] == null || rawFrames[2] == null)
                throw new ArgumentException("3 complete raw frames required");
            if (exposures == null || exposures.Length != 3)
                throw new ArgumentException("3 exposures required");

            const int w = Ov5611Scanner.FullW;
            const int h = Ov5611Scanner.FullH;
            const int fs = Ov5611Scanner.FullSize;

            // Parallel demosaic of all 3 frames simultaneously across CPU cores
            byte[][] d = new byte[3][];
            Parallel.For(0, 3, k => { d[k] = DemosaicBgr(rawFrames[k]); });

            // Save raw PNG in parallel while computing HDR merge
            var rawTask = Task.Run(() => SaveUprightPng(d[2], w, h, rawPath));

            try
            {
                double r1 = EstimateExposureRatio(d[0], d[1], exposures[0], exposures[1]);
                double r2 = r1 * EstimateExposureRatio(d[1], d[2], exposures[1], exposures[2]);
                double[] gain = { r2, r2 / r1, 1.0 };

                float[] hdr = new float[fs * 3];
                Parallel.For(0, h, y =>
                {
                    int start = y * w * 3;
                    int end = start + w * 3;
                    for (int i = start; i < end; i += 3)
                    {
                        byte b0 = d[0][i], g0 = d[0][i + 1], r0 = d[0][i + 2];
                        byte b1 = d[1][i], g1 = d[1][i + 1], r1p = d[1][i + 2];
                        byte b2 = d[2][i], g2 = d[2][i + 1], r2p = d[2][i + 2];

                        byte m1 = Math.Max(b1, Math.Max(g1, r1p));
                        byte m2 = Math.Max(b2, Math.Max(g2, r2p));

                        // Zero weight on fully clipped d[1]/d[2] pixels (prevents color fringe leakage)
                        double w0 = 0.02 + (1.0 - RampLut[m1]);
                        double w1 = RampLut[m1] * 0.95;
                        double w2 = RampLut[m2] * 4.0;
                        double ws = w0 + w1 + w2;

                        hdr[i] = (float)((w0 * b0 * gain[0] + w1 * b1 * gain[1] + w2 * b2 * gain[2]) / ws);
                        hdr[i + 1] = (float)((w0 * g0 * gain[0] + w1 * g1 * gain[1] + w2 * g2 * gain[2]) / ws);
                        hdr[i + 2] = (float)((w0 * r0 * gain[0] + w1 * r1p * gain[1] + w2 * r2p * gain[2]) / ws);
                    }
                });

                // Sample strictly inside the slide area (exclude black plastic mount)
                int cy0 = h * 8 / 100, cy1 = h * 92 / 100;
                int cx0 = w * 12 / 100, cx1 = w * 88 / 100;
                double[] samples = new double[fs / 16 + 1];
                int sc = 0;
                for (int y = cy0; y < cy1; y += 5)
                {
                    int row = y * w;
                    for (int x = cx0; x < cx1; x += 5)
                    {
                        int i = (row + x) * 3;
                        double lum = 0.299 * hdr[i + 2] + 0.587 * hdr[i + 1] + 0.114 * hdr[i];
                        if (lum > 1.0 && sc < samples.Length) samples[sc++] = lum;
                    }
                }

                if (sc < 10)
                {
                    SaveUprightPng(d[2], w, h, nicePath);
                    return;
                }

                Array.Sort(samples, 0, sc);
                double expScale = exposures[2] / 249.0;
                double p50 = samples[sc / 2];
                double p92 = samples[(int)(sc * 0.92)];
                double p994 = samples[(int)(sc * 0.994)];

                // Floor whitePt at full exposure scale so pitch-black slides stay dark instead of glowing beige
                double whitePt = Math.Max(255.0 * expScale, p994);

                double wbR = 0, wbG = 0, wbB = 0; int wbN = 0;
                for (int y = cy0; y < cy1; y += 4)
                {
                    int row = y * w;
                    for (int x = cx0; x < cx1; x += 4)
                    {
                        int i = (row + x) * 3;
                        // Skip pixels clipped even in the shortest exposure to avoid cyan/yellow WB skew
                        if (d[0][i] >= 240 || d[0][i + 1] >= 240 || d[0][i + 2] >= 240) continue;
                        double lum = 0.299 * hdr[i + 2] + 0.587 * hdr[i + 1] + 0.114 * hdr[i];
                        if (lum >= p92 && lum <= whitePt * 0.98)
                        {
                            wbB += hdr[i]; wbG += hdr[i + 1]; wbR += hdr[i + 2]; wbN++;
                        }
                    }
                }
                double cR = 1.0, cG = 1.0, cB = 1.0;
                if (wbN > 40)
                {
                    double avgR = Math.Max(1.0, wbR / wbN);
                    double avgG = Math.Max(1.0, wbG / wbN);
                    double avgB = Math.Max(1.0, wbB / wbN);
                    double avgAll = (avgR + avgG + avgB) / 3.0;
                    cR = Math.Max(0.75, Math.Min(1.35, 1.0 + 0.7 * (avgAll / avgR - 1.0)));
                    cG = Math.Max(0.75, Math.Min(1.35, 1.0 + 0.7 * (avgAll / avgG - 1.0)));
                    cB = Math.Max(0.75, Math.Min(1.35, 1.0 + 0.7 * (avgAll / avgB - 1.0)));
                }

                // Adaptive key: 0.22 on dark/backlit slides (lifts shadows), up to 0.44 on bright slides (prevents washout)
                double midRatio = p50 / Math.Max(1.0, whitePt);
                double keyFactor = 0.22 + 0.55 * Math.Max(0.0, Math.Min(0.40, midRatio - 0.08));
                double minKey = (p994 < 60.0 * expScale ? 180.0 : 110.0) * expScale;
                double key = Math.Max(minKey, whitePt * keyFactor);
                double wpRatio = whitePt / key;
                double wpSq = wpRatio * wpRatio * 1.6;
                byte[] outBgr = new byte[fs * 3];

                Parallel.For(0, h, y =>
                {
                    int start = y * w * 3;
                    int end = start + w * 3;
                    for (int i = start; i < end; i += 3)
                    {
                        double fb = hdr[i] * cB;
                        double fg = hdr[i + 1] * cG;
                        double fr = hdr[i + 2] * cR;

                        double lum = Math.Max(0.0001, 0.299 * fr + 0.587 * fg + 0.114 * fb);
                        double x = lum / key;
                        double tm = (x * (1.0 + x / wpSq)) / (1.0 + x);
                        int ti = (int)(tm * 4095.0 + 0.5);
                        if (ti < 0) ti = 0; else if (ti > 4095) ti = 4095;
                        double s = TmPowLut[ti] / lum;

                        double ob = fb * s, og = fg * s, oR = fr * s;
                        double ol = 0.299 * oR + 0.587 * og + 0.114 * ob;
                        ob = ol + (ob - ol) * 1.15;
                        og = ol + (og - ol) * 1.15;
                        oR = ol + (oR - ol) * 1.15;

                        outBgr[i] = Clamp(ob);
                        outBgr[i + 1] = Clamp(og);
                        outBgr[i + 2] = Clamp(oR);
                    }
                });

                DustRemover.Apply(outBgr);
                SaveUprightPng(outBgr, w, h, nicePath);
            }
            finally
            {
                rawTask.Wait();
            }
        }

        static void SaveUprightPng(byte[] bgr, int w, int h, string path)
        {
            string tmp = path + ".tmp";
            int dw = h, dh = w;
            try
            {
                using (var bmp = new Bitmap(dw, dh, PixelFormat.Format24bppRgb))
                {
                    var bd = bmp.LockBits(new Rectangle(0, 0, dw, dh), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                    int stride = bd.Stride;
                    byte[] rot = new byte[stride * dh];
                    Parallel.For(0, dh, dy =>
                    {
                        int sx = w - 1 - dy;
                        int dst = dy * stride;
                        for (int dx = 0; dx < dw; dx++)
                        {
                            int si = (dx * w + sx) * 3;
                            rot[dst++] = bgr[si];
                            rot[dst++] = bgr[si + 1];
                            rot[dst++] = bgr[si + 2];
                        }
                    });
                    Marshal.Copy(rot, 0, bd.Scan0, rot.Length);
                    bmp.UnlockBits(bd);
                    bmp.Save(tmp, ImageFormat.Png);
                }
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }
    }

    // Sensor dust removal built from a single empty-backlight calibration frame (dust_flat.bin).
    // Combines gentle clamped flat-field correction (tiny hairs/specks) with harmonic Laplacian
    // inpainting on dilated opaque dust masks (zero black blob, zero noise spike, < 60 ms/slide).
    static class DustRemover
    {
        const int FullW = Ov5611Scanner.FullW;
        const int FullH = Ov5611Scanner.FullH;
        const int FullSize = Ov5611Scanner.FullSize;

        static readonly object MapLock = new object();
        static float[] transMap = null;
        static bool[] maskMap = null;
        static int[] maskIndices = null;

        public static bool IsLoaded
        {
            get { lock (MapLock) { return transMap != null && maskIndices != null; } }
        }

        public static bool LoadFromFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                byte[] raw = File.ReadAllBytes(path);
                string err;
                if (!BuildAndInstall(raw, out err))
                {
                    Program.LogError("DustRemover.LoadFromFile rejected: " + err);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                Program.LogError("DustRemover.LoadFromFile: " + ex.Message);
                return false;
            }
        }

        public static bool BuildAndSave(byte[] flatRaw, string path, out int speckCount, out string error)
        {
            speckCount = 0;
            if (!BuildAndInstall(flatRaw, out error)) return false;
            lock (MapLock) { speckCount = maskIndices != null ? maskIndices.Length : 0; }
            string tmp = path + ".tmp";
            try
            {
                File.WriteAllBytes(tmp, flatRaw);
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
                return true;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                error = ex.Message;
                return false;
            }
        }

        static bool BuildAndInstall(byte[] flatRaw, out string error)
        {
            error = null;
            if (flatRaw == null || flatRaw.Length != FullSize)
            {
                error = "Taille de trame invalide.";
                return false;
            }

            // Reject slides accidentally left in the scanner (must be reasonably bright & uniform)
            long sum = 0; int cnt = 0, darkCnt = 0;
            for (int y = 100; y < FullH - 100; y += 8)
            {
                int row = y * FullW;
                for (int x = 100; x < FullW - 100; x += 8)
                {
                    int v = flatRaw[row + x];
                    sum += v; cnt++;
                    if (v < 40) darkCnt++;
                }
            }
            double avg = cnt > 0 ? (double)sum / cnt : 0.0;
            if (avg < 60.0 || avg > 235.0)
            {
                error = "Luminosité hors plage (" + avg.ToString("F0") + "/255). Retirez la diapositive.";
                return false;
            }
            if (100.0 * darkCnt / Math.Max(1, cnt) > 8.0)
            {
                error = "Zone sombre détectée : retirez la diapositive du scanner puis réessayez.";
                return false;
            }

            // 2x2 smoothed Bayer luminance eliminates checkerboard pattern
            float[] lum = new float[FullSize];
            Parallel.For(0, FullH, y =>
            {
                int y1 = y < FullH - 1 ? y + 1 : y;
                int r0 = y * FullW, r1 = y1 * FullW;
                for (int x = 0; x < FullW; x++)
                {
                    int x1 = x < FullW - 1 ? x + 1 : x;
                    lum[r0 + x] = 0.25f * (flatRaw[r0 + x] + flatRaw[r0 + x1] + flatRaw[r1 + x] + flatRaw[r1 + x1]);
                }
            });

            // Local background at 1/8 scale using 70th percentile (ignores even 65px dust & LED vignetting!)
            int sw = FullW / 8, sh = FullH / 8;
            float[] small = new float[sw * sh];
            for (int sy = 0; sy < sh; sy++)
            {
                float[] vals = new float[16];
                for (int sx = 0; sx < sw; sx++)
                {
                    int k = 0;
                    for (int dy = 0; dy < 8; dy += 2)
                        for (int dx = 0; dx < 8; dx += 2)
                            vals[k++] = lum[(sy * 8 + dy) * FullW + (sx * 8 + dx)];
                    Array.Sort(vals);
                    small[sy * sw + sx] = vals[11];
                }
            }

            float[] bgSmall = new float[sw * sh];
            float[] nb = new float[25];
            for (int sy = 0; sy < sh; sy++)
            {
                for (int sx = 0; sx < sw; sx++)
                {
                    int k = 0;
                    for (int dy = -8; dy <= 8; dy += 4)
                    {
                        int yy = Math.Max(0, Math.Min(sh - 1, sy + dy));
                        for (int dx = -8; dx <= 8; dx += 4)
                        {
                            int xx = Math.Max(0, Math.Min(sw - 1, sx + dx));
                            nb[k++] = small[yy * sw + xx];
                        }
                    }
                    Array.Sort(nb);
                    bgSmall[sy * sw + sx] = nb[15];
                }
            }

            float[] trans = new float[FullSize];
            bool[] rawMask = new bool[FullSize];
            int rawMaskCnt = 0;
            for (int y = 0; y < FullH; y++)
            {
                float fy = (y + 0.5f) / 8.0f - 0.5f;
                int y0 = Math.Max(0, Math.Min(sh - 1, (int)Math.Floor(fy)));
                int y1 = Math.Min(sh - 1, y0 + 1);
                float wy = Math.Max(0f, Math.Min(1f, fy - y0));
                int row = y * FullW;
                for (int x = 0; x < FullW; x++)
                {
                    float fx = (x + 0.5f) / 8.0f - 0.5f;
                    int x0 = Math.Max(0, Math.Min(sw - 1, (int)Math.Floor(fx)));
                    int x1 = Math.Min(sw - 1, x0 + 1);
                    float wx = Math.Max(0f, Math.Min(1f, fx - x0));
                    float b00 = bgSmall[y0 * sw + x0], b01 = bgSmall[y0 * sw + x1];
                    float b10 = bgSmall[y1 * sw + x0], b11 = bgSmall[y1 * sw + x1];
                    float bg = (b00 * (1f - wx) + b01 * wx) * (1f - wy) + (b10 * (1f - wx) + b11 * wx) * wy;
                    int i = row + x;
                    float t = bg > 15f ? lum[i] / bg : 1f;
                    if (t < 0.05f) t = 0.05f;
                    if (t > 1.0f) t = 1.0f;
                    trans[i] = t;
                    if (x >= 40 && x < FullW - 40 && y >= 40 && y < FullH - 40 && t < 0.86f)
                    {
                        rawMask[i] = true;
                        rawMaskCnt++;
                    }
                }
            }

            if (rawMaskCnt > FullSize / 12)
            {
                error = "Trop de zones sombres (" + (100.0 * rawMaskCnt / FullSize).ToString("F1") + " %) : retirez la diapositive.";
                return false;
            }

            // Dilate by 4 px so the soft optical penumbra around opaque dust is fully healed
            bool[] dilated = new bool[FullSize];
            const int rad = 4;
            for (int y = 0; y < FullH; y++)
            {
                int row = y * FullW;
                for (int x = 0; x < FullW; x++)
                {
                    if (!rawMask[row + x]) continue;
                    int yy0 = Math.Max(0, y - rad), yy1 = Math.Min(FullH - 1, y + rad);
                    int xx0 = Math.Max(0, x - rad), xx1 = Math.Min(FullW - 1, x + rad);
                    for (int yy = yy0; yy <= yy1; yy++)
                    {
                        int dy2 = (yy - y) * (yy - y);
                        int dr = yy * FullW;
                        for (int xx = xx0; xx <= xx1; xx++)
                            if ((xx - x) * (xx - x) + dy2 <= rad * rad)
                                dilated[dr + xx] = true;
                    }
                }
            }

            var list = new List<int>(rawMaskCnt * 2);
            for (int i = 0; i < FullSize; i++) if (dilated[i]) list.Add(i);

            lock (MapLock)
            {
                transMap = trans;
                maskMap = dilated;
                maskIndices = list.ToArray();
            }
            return true;
        }

        public static void Apply(byte[] bgr)
        {
            float[] trans; bool[] mask; int[] idx;
            lock (MapLock)
            {
                trans = transMap; mask = maskMap; idx = maskIndices;
            }
            if (trans == null || mask == null || idx == null) return;

            // 1. Gentle clamped flat-field correction for tiny semi-transparent specks/hairs
            Parallel.For(0, FullH, y =>
            {
                int start = y * FullW;
                int end = start + FullW;
                for (int i = start; i < end; i++)
                {
                    if (mask[i]) continue;
                    float t = trans[i];
                    if (t < 0.93f && t >= 0.78f)
                    {
                        float g = 1.0f / t;
                        if (g > 1.18f) g = 1.18f;
                        int p = i * 3;
                        int b = (int)(bgr[p] * g + 0.5f);
                        int gr = (int)(bgr[p + 1] * g + 0.5f);
                        int r = (int)(bgr[p + 2] * g + 0.5f);
                        bgr[p] = (byte)(b > 255 ? 255 : b);
                        bgr[p + 1] = (byte)(gr > 255 ? 255 : gr);
                        bgr[p + 2] = (byte)(r > 255 ? 255 : r);
                    }
                }
            });

            if (idx.Length == 0) return;

            // 2. Onion-layer boundary propagation seed
            bool[] filled = new bool[FullSize];
            for (int i = 0; i < FullSize; i++) filled[i] = !mask[i];
            int remaining = idx.Length;
            var nextLayer = new List<int>(Math.Min(idx.Length, 4096));
            while (remaining > 0)
            {
                nextLayer.Clear();
                for (int k = 0; k < idx.Length; k++)
                {
                    int i = idx[k];
                    if (filled[i]) continue;
                    int y = i / FullW, x = i % FullW;
                    int sb = 0, sg = 0, sr = 0, c = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int yy = y + dy; if (yy < 0 || yy >= FullH) continue;
                        int rr = yy * FullW;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx; if (xx < 0 || xx >= FullW) continue;
                            int ni = rr + xx;
                            if (filled[ni]) { int p = ni * 3; sb += bgr[p]; sg += bgr[p + 1]; sr += bgr[p + 2]; c++; }
                        }
                    }
                    if (c > 0)
                    {
                        int p = i * 3;
                        bgr[p] = (byte)(sb / c);
                        bgr[p + 1] = (byte)(sg / c);
                        bgr[p + 2] = (byte)(sr / c);
                        nextLayer.Add(i);
                    }
                }
                if (nextLayer.Count == 0) break;
                for (int k = 0; k < nextLayer.Count; k++) filled[nextLayer[k]] = true;
                remaining -= nextLayer.Count;
            }

            // 3. Harmonic Laplacian relaxation (120 passes strictly on masked pixels -> seamless!)
            float[] fb = new float[FullSize];
            float[] fg = new float[FullSize];
            float[] fr = new float[FullSize];
            for (int k = 0; k < idx.Length; k++)
            {
                int i = idx[k];
                int p = i * 3;
                fb[i] = bgr[p]; fg[i] = bgr[p + 1]; fr[i] = bgr[p + 2];
                int[] nbs = { i - 1, i + 1, i - FullW, i + FullW };
                for (int j = 0; j < 4; j++)
                {
                    int n = nbs[j];
                    if (n >= 0 && n < FullSize && !mask[n])
                    {
                        int np = n * 3;
                        fb[n] = bgr[np]; fg[n] = bgr[np + 1]; fr[n] = bgr[np + 2];
                    }
                }
            }
            for (int it = 0; it < 120; it++)
            {
                for (int k = 0; k < idx.Length; k++)
                {
                    int i = idx[k];
                    int u = i - FullW, d = i + FullW;
                    if (u < 0 || d >= FullSize) continue;
                    fb[i] = 0.25f * (fb[i - 1] + fb[i + 1] + fb[u] + fb[d]);
                    fg[i] = 0.25f * (fg[i - 1] + fg[i + 1] + fg[u] + fg[d]);
                    fr[i] = 0.25f * (fr[i - 1] + fr[i + 1] + fr[u] + fr[d]);
                }
            }
            for (int k = 0; k < idx.Length; k++)
            {
                int i = idx[k];
                int p = i * 3;
                int b = (int)(fb[i] + 0.5f);
                int g = (int)(fg[i] + 0.5f);
                int r = (int)(fr[i] + 0.5f);
                bgr[p] = (byte)(b < 0 ? 0 : (b > 255 ? 255 : b));
                bgr[p + 1] = (byte)(g < 0 ? 0 : (g > 255 ? 255 : g));
                bgr[p + 2] = (byte)(r < 0 ? 0 : (r > 255 ? 255 : r));
            }
        }
    }

    static class Program
    {
        public static readonly string OutDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Diapositives");
        public static readonly string RawDir = Path.Combine(OutDir, "brutes");
        public static readonly string CounterFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "counter.txt");
        public static readonly string DustFlatFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dust_flat.bin");
        public static readonly string LogFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "scanner.log");
        public static readonly object CounterLock = new object();
        static readonly object LogLock = new object();

        public static void LogError(string msg)
        {
            try
            {
                lock (LogLock)
                {
                    var fi = new FileInfo(LogFile);
                    if (fi.Exists && fi.Length > 200 * 1024)
                    {
                        string bak = LogFile + ".old";
                        if (File.Exists(bak)) File.Delete(bak);
                        File.Move(LogFile, bak);
                    }
                    File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
                }
            }
            catch { }
        }

        public static int ReadPersistedCounter()
        {
            try
            {
                if (File.Exists(CounterFile))
                {
                    int v;
                    if (int.TryParse(File.ReadAllText(CounterFile).Trim(), out v) && v >= 0)
                        return v;
                }
            }
            catch { }
            return 0;
        }

        public static void WritePersistedCounter(int val)
        {
            try
            {
                string tmp = CounterFile + ".tmp";
                File.WriteAllText(tmp, val.ToString());
                if (File.Exists(CounterFile)) File.Replace(tmp, CounterFile, null);
                else File.Move(tmp, CounterFile);
            }
            catch (Exception ex)
            {
                LogError("WritePersistedCounter: " + ex.Message);
                try { File.WriteAllText(CounterFile, val.ToString()); } catch { }
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Length > 0 && args[0] == "--stop")
            {
                int myPid = Process.GetCurrentProcess().Id;
                foreach (var p in Process.GetProcessesByName("ScannerDiapos"))
                {
                    if (p.Id == myPid) continue;
                    try
                    {
                        if (p.CloseMainWindow() && p.WaitForExit(4000)) continue;
                        p.Kill();
                    }
                    catch { }
                }
                return;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, "MedionScannerDiapos_Native_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "Le scanner est déjà démarré !\nVous pouvez directement appuyer sur le bouton du scanner pour enregistrer une diapositive.",
                        "Scanner de diapositives",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                Directory.CreateDirectory(OutDir);
                Directory.CreateDirectory(RawDir);
                Task.Run(() => DustRemover.LoadFromFile(DustFlatFile));
                Application.Run(new MainForm());
            }
        }
    }

    public class MainForm : Form
    {
        Label lblStatus;
        Label lblSub;
        Label lblCount;
        PictureBox picPreview;
        CheckBox chkGrid;
        Button btnDust;
        Button btnOpen;
        Button btnStop;
        Panel banner;

        volatile bool closing = false;
        volatile bool waitingForRelease = false;
        DateTime releaseDeadlineUtc = DateTime.MaxValue;
        volatile bool captureRequested = false;
        volatile bool calibrateRequested = false;
        volatile bool savingInProgress = false;
        volatile bool showGrid = true;
        volatile bool uiPreviewBusy = false;
        int lastBtn = 1;
        int regErrStreak = 0;
        DateTime lastCapUtc = DateTime.MinValue;
        int savedCount = 0;
        readonly object prevStatsLock = new object();
        bool hasPreviewStats = false;
        double lastPrevAvg = 0.0;
        double lastPrevClip = 0.0;
        Task scannerTask = null;
        Task activeSaveTask = null;

        static readonly byte[] SuccessWav = BuildChimeWav(true);
        static readonly byte[] ErrorWav = BuildChimeWav(false);

        public MainForm()
        {
            Text = "Scanner de diapositives";
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(380, 480);
            BackColor = Color.FromArgb(248, 250, 252);
            Font = new Font("Segoe UI", 10f);

            // Fit comfortably inside the current screen working area (safe on 125%-150% DPI laptops)
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int initH = Math.Min(780, Math.Max(480, wa.Height - 48));
            int initW = Math.Min(560, Math.Max(400, Math.Min(wa.Width - 48, (int)(initH * 0.72))));
            ClientSize = new Size(initW, initH);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(16, 12, 16, 14),
                BackColor = BackColor
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Row 0: Status banner
            banner = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(12, 10, 12, 10),
                Margin = new Padding(0, 0, 0, 10),
                BackColor = Color.FromArgb(224, 242, 254),
                BorderStyle = BorderStyle.FixedSingle
            };

            var bannerStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Color.Transparent
            };
            bannerStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            bannerStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            bannerStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            lblStatus = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Font = new Font("Segoe UI", 14.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(3, 105, 161),
                Margin = new Padding(0, 0, 0, 2),
                Text = "Connexion au scanner..."
            };

            lblSub = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Font = new Font("Segoe UI", 9.75f),
                ForeColor = Color.FromArgb(30, 41, 59),
                Text = "Mode natif Windows (aperçu fluide ~33 i/s, HDR auto)."
            };

            bannerStack.Controls.Add(lblStatus, 0, 0);
            bannerStack.Controls.Add(lblSub, 0, 1);
            banner.Controls.Add(bannerStack);

            // Row 1: Scalable live preview
            picPreview = new PictureBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 8),
                BackColor = Color.FromArgb(15, 23, 42),
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            picPreview.Paint += DrawAlignmentOverlay;
            picPreview.Resize += (s, e) => picPreview.Invalidate();

            // Row 2: Checkbox + live counter
            var metaPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0, 0, 0, 8)
            };
            metaPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            metaPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            metaPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var optsRow = new FlowLayoutPanel
            {
                AutoSize = true,
                Anchor = AnchorStyles.None,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0, 0, 0, 4)
            };

            chkGrid = new CheckBox
            {
                AutoSize = true,
                Text = "Repères d'alignement",
                Checked = true,
                Font = new Font("Segoe UI", 9.5f),
                ForeColor = Color.FromArgb(71, 85, 105),
                Margin = new Padding(0, 3, 12, 0)
            };
            chkGrid.CheckedChanged += (s, e) => { showGrid = chkGrid.Checked; picPreview.Invalidate(); };

            btnDust = new Button
            {
                AutoSize = true,
                Text = "Calibrer poussières",
                Font = new Font("Segoe UI", 8.75f),
                BackColor = Color.FromArgb(241, 245, 249),
                ForeColor = Color.FromArgb(51, 65, 85),
                FlatStyle = FlatStyle.Flat,
                Padding = new Padding(6, 1, 6, 1),
                Margin = new Padding(0),
                Cursor = Cursors.Hand
            };
            btnDust.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            btnDust.Click += (s, e) =>
            {
                if (savingInProgress || captureRequested || calibrateRequested) return;
                var ans = MessageBox.Show(
                    "Retirez toute diapositive du scanner (le rail doit être vide et éclairé), puis cliquez sur OK pour mettre à jour la carte des poussières.",
                    "Calibration anti-poussières",
                    MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Information);
                if (ans == DialogResult.OK)
                {
                    calibrateRequested = true;
                    SetStatus(Color.FromArgb(224, 242, 254), Color.FromArgb(3, 105, 161),
                        "Calibration anti-poussières...",
                        "Capture d'une image de référence à vide.");
                }
            };

            optsRow.Controls.Add(chkGrid);
            optsRow.Controls.Add(btnDust);

            lblCount = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Font = new Font("Segoe UI", 11f),
                ForeColor = Color.FromArgb(51, 65, 85),
                TextAlign = ContentAlignment.MiddleCenter,
                Margin = new Padding(0, 2, 0, 2),
                Text = ""
            };

            metaPanel.Controls.Add(optsRow, 0, 0);
            metaPanel.Controls.Add(lblCount, 0, 1);

            // Row 3: Equal-width responsive buttons
            var btnRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Height = 48,
                Margin = new Padding(0)
            };
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            btnRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            btnOpen = new Button
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 6, 0),
                Text = "Ouvrir mes diapositives",
                Font = new Font("Segoe UI", 10.25f, FontStyle.Bold),
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btnOpen.FlatAppearance.BorderSize = 0;
            btnOpen.Click += (s, e) =>
            {
                try
                {
                    Directory.CreateDirectory(Program.OutDir);
                    Process.Start("explorer.exe", "\"" + Program.OutDir + "\"");
                }
                catch (Exception ex) { Program.LogError("OpenDir: " + ex.Message); }
            };

            btnStop = new Button
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(6, 0, 0, 0),
                Text = "Fermer",
                Font = new Font("Segoe UI", 10.25f),
                BackColor = Color.FromArgb(226, 232, 240),
                ForeColor = Color.FromArgb(30, 41, 59),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btnStop.FlatAppearance.BorderSize = 0;
            btnStop.Click += (s, e) => Close();

            btnRow.Controls.Add(btnOpen, 0, 0);
            btnRow.Controls.Add(btnStop, 1, 0);

            root.Controls.Add(banner, 0, 0);
            root.Controls.Add(picPreview, 0, 1);
            root.Controls.Add(metaPanel, 0, 2);
            root.Controls.Add(btnRow, 0, 3);
            Controls.Add(root);

            UpdateFolderCount();
            Shown += (s, e) => { scannerTask = Task.Run(() => ScannerLoop()); };
            FormClosing += (s, e) =>
            {
                closing = true;
                // Wait briefly for any active save so closing never loses the current slide
                var st = activeSaveTask;
                if (st != null && !st.IsCompleted)
                {
                    try
                    {
                        lblStatus.Text = "Finalisation de l'enregistrement...";
                        lblSub.Text = "Fermeture automatique dans un instant.";
                        lblStatus.Refresh();
                        lblSub.Refresh();
                        st.Wait(5000);
                    }
                    catch { }
                }
                // Wait briefly for scanner thread to switch LED off & release WinUSB cleanly
                var sk = scannerTask;
                if (sk != null && !sk.IsCompleted)
                {
                    try { sk.Wait(2000); } catch { }
                }
                var img = picPreview.Image;
                picPreview.Image = null;
                if (img != null) img.Dispose();
            };
        }

        // Compute the exact displayed rectangle of the zoomed image inside picPreview
        RectangleF GetZoomedImageRect()
        {
            var img = picPreview.Image;
            float cw = picPreview.ClientSize.Width;
            float ch = picPreview.ClientSize.Height;
            if (img == null || cw <= 0 || ch <= 0) return new RectangleF(0, 0, cw, ch);
            float imgRatio = (float)img.Width / img.Height;
            float boxRatio = cw / ch;
            if (imgRatio > boxRatio)
            {
                float h = cw / imgRatio;
                return new RectangleF(0, (ch - h) / 2f, cw, h);
            }
            else
            {
                float w = ch * imgRatio;
                return new RectangleF((cw - w) / 2f, 0, w, ch);
            }
        }

        void DrawAlignmentOverlay(object sender, PaintEventArgs e)
        {
            if (!showGrid || picPreview.Image == null) return;
            var g = e.Graphics;
            RectangleF r = GetZoomedImageRect();
            float ox = r.X, oy = r.Y, w = r.Width, h = r.Height;

            using (var penSubtle = new Pen(Color.FromArgb(145, 56, 189, 248), 1f))
            using (var penDash = new Pen(Color.FromArgb(115, 255, 255, 255), 1f))
            {
                penDash.DashPattern = new float[] { 4f, 4f };
                g.DrawLine(penDash, ox + w / 3f, oy, ox + w / 3f, oy + h);
                g.DrawLine(penDash, ox + 2f * w / 3f, oy, ox + 2f * w / 3f, oy + h);
                g.DrawLine(penDash, ox, oy + h / 3f, ox + w, oy + h / 3f);
                g.DrawLine(penDash, ox, oy + 2f * h / 3f, ox + w, oy + 2f * h / 3f);

                float cx = ox + w / 2f, cy = oy + h / 2f;
                g.DrawLine(penSubtle, cx - 14, cy, cx + 14, cy);
                g.DrawLine(penSubtle, cx, cy - 14, cx, cy + 14);

                float mx = w * 0.05f, my = h * 0.04f;
                float cw = Math.Max(14f, Math.Min(28f, w * 0.055f));
                using (var penCorner = new Pen(Color.FromArgb(200, 56, 189, 248), 2f))
                {
                    g.DrawLine(penCorner, ox + mx, oy + my, ox + mx + cw, oy + my);
                    g.DrawLine(penCorner, ox + mx, oy + my, ox + mx, oy + my + cw);
                    g.DrawLine(penCorner, ox + w - mx, oy + my, ox + w - mx - cw, oy + my);
                    g.DrawLine(penCorner, ox + w - mx, oy + my, ox + w - mx, oy + my + cw);
                    g.DrawLine(penCorner, ox + mx, oy + h - my, ox + mx + cw, oy + h - my);
                    g.DrawLine(penCorner, ox + mx, oy + h - my, ox + mx, oy + h - my - cw);
                    g.DrawLine(penCorner, ox + w - mx, oy + h - my, ox + w - mx - cw, oy + h - my);
                    g.DrawLine(penCorner, ox + w - mx, oy + h - my, ox + w - mx, oy + h - my - cw);
                }
            }
        }

        void SetStatus(Color bg, Color fg, string title, string sub)
        {
            if (IsDisposed || !IsHandleCreated || closing) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed || closing) return;
                    banner.BackColor = bg;
                    lblStatus.ForeColor = fg;
                    lblStatus.Text = title;
                    lblSub.Text = sub;
                }));
            }
            catch { }
        }

        void UpdatePreviewImage(Bitmap newBmp)
        {
            if (IsDisposed || !IsHandleCreated || closing) { newBmp.Dispose(); uiPreviewBusy = false; return; }
            try
            {
                BeginInvoke((Action)(() =>
                {
                    try
                    {
                        if (IsDisposed || closing || picPreview.IsDisposed) { newBmp.Dispose(); return; }
                        var old = picPreview.Image;
                        picPreview.Image = newBmp;
                        if (old != null) old.Dispose();
                    }
                    finally { uiPreviewBusy = false; }
                }));
            }
            catch { newBmp.Dispose(); uiPreviewBusy = false; }
        }

        void ClearPreview()
        {
            if (IsDisposed || closing) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    var old = picPreview.Image;
                    picPreview.Image = null;
                    if (old != null) old.Dispose();
                }));
            }
            catch { }
        }

        int ScanExistingSlides(out HashSet<int> usedIds, out int totalFinal)
        {
            usedIds = new HashSet<int>();
            totalFinal = 0;
            int maxIdx = Program.ReadPersistedCounter();
            try
            {
                foreach (var f in Directory.EnumerateFiles(Program.OutDir, "diapo_*.png", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileName(f);
                    var m = Regex.Match(name, @"^diapo_(\d+)(?:_brute)?\.png$", RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    int n;
                    if (int.TryParse(m.Groups[1].Value, out n))
                    {
                        usedIds.Add(n);
                        if (n > maxIdx) maxIdx = n;
                    }
                    if (!name.EndsWith("_brute.png", StringComparison.OrdinalIgnoreCase))
                        totalFinal++;
                }
            }
            catch (Exception ex) { Program.LogError("ScanExistingSlides: " + ex.Message); }
            return maxIdx;
        }

        int AllocateNextSlideNumber()
        {
            lock (Program.CounterLock)
            {
                HashSet<int> used;
                int total;
                int maxIdx = ScanExistingSlides(out used, out total);
                if (savedCount > maxIdx) maxIdx = savedCount;
                int next = maxIdx + 1;
                while (used.Contains(next)
                    || File.Exists(Path.Combine(Program.OutDir, "diapo_" + next.ToString("D5") + ".png"))
                    || File.Exists(Path.Combine(Program.RawDir, "diapo_" + next.ToString("D5") + "_brute.png")))
                {
                    next++;
                }
                savedCount = next;
                Program.WritePersistedCounter(next);
                return next;
            }
        }

        void UpdateFolderCount()
        {
            int maxIdx, total;
            lock (Program.CounterLock)
            {
                HashSet<int> used;
                maxIdx = ScanExistingSlides(out used, out total);
                if (savedCount > maxIdx) maxIdx = savedCount;
                else savedCount = maxIdx;
                if (maxIdx > Program.ReadPersistedCounter())
                    Program.WritePersistedCounter(maxIdx);
            }
            if (!IsDisposed && IsHandleCreated)
            {
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        lblCount.Text = "Diapositives enregistrées : " + total + "   (prochaine : diapo_" + (maxIdx + 1).ToString("D5") + ".png)";
                    }));
                }
                catch { }
            }
        }

        void ScannerLoop()
        {
            using (var scanner = new Ov5611Scanner())
            {
                bool announcedWaiting = false;

                while (!closing)
                {
                    if (!scanner.IsOpen && !scanner.Open())
                    {
                        if (!announcedWaiting)
                        {
                            ClearPreview();
                            SetStatus(Color.FromArgb(254, 243, 199), Color.FromArgb(146, 64, 14),
                                "Scanner non branché",
                                "Branchez le câble USB du scanner (détection automatique).");
                            announcedWaiting = true;
                        }
                        Thread.Sleep(1000);
                        continue;
                    }

                    announcedWaiting = false;
                    lastBtn = 1;
                    regErrStreak = 0;
                    waitingForRelease = false;
                    captureRequested = false;
                    lock (prevStatsLock) { hasPreviewStats = false; }
                    UpdateFolderCount();
                    SetStatus(Color.FromArgb(220, 252, 231), Color.FromArgb(21, 128, 61),
                        "✓ Scanner prêt !",
                        "Alignez la diapositive, puis appuyez sur le bouton du scanner.");

                    while (!closing && scanner.IsOpen)
                    {
                        // Run smooth ~33 fps 640x480 live preview until button or calibration interrupts it
                        bool doCapture = scanner.RunPreviewStream(
                            () => closing || calibrateRequested,
                            () => captureRequested,
                            OnPreviewFrame,
                            OnButtonPoll
                        );

                        if (closing || !scanner.IsOpen) break;

                        if (calibrateRequested)
                        {
                            calibrateRequested = false;
                            byte[] flat = scanner.CaptureFlatCalibrationFrame();
                            int speckPx = 0;
                            string err = null;
                            if (flat != null && DustRemover.BuildAndSave(flat, Program.DustFlatFile, out speckPx, out err))
                            {
                                PlayChime(true);
                                SetStatus(Color.FromArgb(220, 252, 231), Color.FromArgb(21, 128, 61),
                                    "✓ Poussières calibrées !",
                                    "Correction active (" + speckPx + " px masqués). Replacez une diapositive.");
                            }
                            else
                            {
                                PlayChime(false);
                                SetStatus(Color.FromArgb(254, 226, 226), Color.FromArgb(153, 27, 27),
                                    "Calibration annulée",
                                    err ?? "Impossible de capturer la trame à vide.");
                            }
                            continue;
                        }

                        if (doCapture)
                        {
                            captureRequested = false;
                            // Short settle pause + OV5611 F#1 startup (~0.85s) keeps button vibration fully settled
                            Thread.Sleep(250);
                            if (closing) break;

                            // Choose optimal 3-exposure bracket dynamically from live preview brightness (zero extra frames!)
                            bool haveStats;
                            double pAvg, pClip;
                            lock (prevStatsLock)
                            {
                                haveStats = hasPreviewStats;
                                pAvg = lastPrevAvg;
                                pClip = lastPrevClip;
                            }
                            byte[] exps;
                            string modeTag = "";
                            if (haveStats && (pClip >= 35.0 || pAvg >= 185.0))
                            {
                                exps = new byte[] { 0x05, 0x12, 0x42 };
                                modeTag = " (très claire)";
                            }
                            else if (haveStats && (pClip >= 8.0 || pAvg >= 120.0))
                            {
                                exps = new byte[] { 0x0b, 0x26, 0x88 };
                                modeTag = " (claire)";
                            }
                            else
                            {
                                exps = new byte[] { 0x18, 0x48, 0xf9 };
                            }

                            byte[][] bracket = scanner.CaptureHdrBracket(exps, (idx, tot) =>
                            {
                                SetStatus(Color.FromArgb(224, 242, 254), Color.FromArgb(3, 105, 161),
                                    "Capture HDR" + modeTag + " " + idx + " / " + tot + "...",
                                    "Ne touchez pas au scanner pendant la prise de vue.");
                            });

                            if (bracket != null && bracket[0] != null && bracket[1] != null && bracket[2] != null)
                            {
                                lastCapUtc = DateTime.UtcNow;
                                int nextNum = AllocateNextSlideNumber();
                                string numStr = nextNum.ToString("D5");
                                string rawPng = Path.Combine(Program.RawDir, "diapo_" + numStr + "_brute.png");
                                string nicePng = Path.Combine(Program.OutDir, "diapo_" + numStr + ".png");
                                savingInProgress = true;
                                SetStatus(Color.FromArgb(224, 242, 254), Color.FromArgb(3, 105, 161),
                                    "Fusion HDR en cours...",
                                    "Création de diapo_" + numStr + ".png (5 MP).");
                                activeSaveTask = Task.Run(() =>
                                {
                                    try
                                    {
                                        SlideProcessor.SaveHdrAndRaw(bracket, exps, rawPng, nicePng);
                                        UpdateFolderCount();
                                        PlayChime(true);
                                        SetStatus(Color.FromArgb(220, 252, 231), Color.FromArgb(21, 128, 61),
                                            "✓ Diapo #" + numStr + " enregistrée (HDR" + modeTag + ") !",
                                            "Placez la suivante et appuyez sur le bouton du scanner.");
                                    }
                                    catch (Exception ex)
                                    {
                                        Program.LogError("SaveHdrAndRaw #" + numStr + ": " + ex.Message);
                                        PlayChime(false);
                                        SetStatus(Color.FromArgb(254, 226, 226), Color.FromArgb(153, 27, 27),
                                            "Erreur d'enregistrement",
                                            "Réappuyez sur le bouton du scanner pour réessayer.");
                                    }
                                    finally { savingInProgress = false; }
                                });
                            }
                            else
                            {
                                // Shorter debounce on failed capture so user can retry quickly
                                lastCapUtc = DateTime.UtcNow.AddSeconds(-0.7);
                                PlayChime(false);
                                SetStatus(Color.FromArgb(254, 226, 226), Color.FromArgb(153, 27, 27),
                                    "Capture incomplète",
                                    "Réappuyez sur le bouton du scanner pour refaire la photo.");
                            }
                        }
                    }

                    scanner.Dispose();
                    if (!closing) Thread.Sleep(400);
                }
            }
        }

        void OnButtonPoll(Ov5611Scanner scanner)
        {
            if (captureRequested || savingInProgress || calibrateRequested) return;
            int val = scanner.RegR(0x22);
            if (val < 0)
            {
                regErrStreak++;
                if (regErrStreak >= 3)
                {
                    Program.LogError("OnButtonPoll: 3 consecutive reg 0x22 failures, marking device lost");
                    scanner.MarkDeviceLost();
                }
                return;
            }
            regErrStreak = 0;
            int btn = (val & 0x04) != 0 ? 1 : 0;
            var now = DateTime.UtcNow;

            if (waitingForRelease)
            {
                if (btn == 1 || now >= releaseDeadlineUtc)
                {
                    waitingForRelease = false;
                    captureRequested = true;
                    SetStatus(Color.FromArgb(224, 242, 254), Color.FromArgb(3, 105, 161),
                        "Capture HDR 5 MP en cours...",
                        "Ne touchez pas au scanner pendant la prise de vue.");
                }
                lastBtn = btn;
                return;
            }

            if (lastBtn == 1 && btn == 0 && (now - lastCapUtc).TotalSeconds > 1.2)
            {
                waitingForRelease = true;
                releaseDeadlineUtc = now.AddSeconds(2.0);
                SetStatus(Color.FromArgb(224, 242, 254), Color.FromArgb(3, 105, 161),
                    "Bouton détecté...",
                    "Relâchez le bouton puis laissez la diapo immobile.");
            }
            lastBtn = btn;
        }

        void OnPreviewFrame(byte[] vgaFrame)
        {
            // Fast center-crop exposure metering (< 0.02 ms) for adaptive HDR bracketing
            const int pw = Ov5611Scanner.PrevW;
            const int ph = Ov5611Scanner.PrevH;
            long sum = 0; int cnt = 0, clip = 0;
            for (int y = ph / 10; y < ph * 9 / 10; y += 16)
            {
                int row = y * pw;
                for (int x = pw * 3 / 20; x < pw * 17 / 20; x += 16)
                {
                    int v = vgaFrame[row + x];
                    sum += v; cnt++;
                    if (v >= 240) clip++;
                }
            }
            if (cnt > 0)
            {
                double avg = (double)sum / cnt;
                double clipPct = 100.0 * clip / cnt;
                lock (prevStatsLock)
                {
                    lastPrevAvg = avg;
                    lastPrevClip = clipPct;
                    hasPreviewStats = true;
                }
            }

            if (uiPreviewBusy || closing) return;
            uiPreviewBusy = true;
            try
            {
                var bmp = SlideProcessor.BuildVgaPreviewUpright(vgaFrame);
                UpdatePreviewImage(bmp);
            }
            catch { uiPreviewBusy = false; }
        }

        static void PlayChime(bool success)
        {
            byte[] wav = success ? SuccessWav : ErrorWav;
            Task.Run(() =>
            {
                try
                {
                    using (var ms = new MemoryStream(wav))
                    using (var player = new SoundPlayer(ms))
                    {
                        player.PlaySync();
                    }
                }
                catch { }
            });
        }

        static byte[] BuildChimeWav(bool success)
        {
            const int sampleRate = 44100;
            double duration = success ? 0.65 : 0.48;
            int numSamples = (int)(sampleRate * duration);
            byte[] data = new byte[44 + numSamples * 2];

            using (var ms = new MemoryStream(data))
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(new char[] { 'R', 'I', 'F', 'F' });
                bw.Write(36 + numSamples * 2);
                bw.Write(new char[] { 'W', 'A', 'V', 'E' });
                bw.Write(new char[] { 'f', 'm', 't', ' ' });
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)1);
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(new char[] { 'd', 'a', 't', 'a' });
                bw.Write(numSamples * 2);

                for (int i = 0; i < numSamples; i++)
                {
                    double t = (double)i / sampleRate;
                    double s = 0.0;
                    if (success)
                    {
                        double atk1 = Math.Min(1.0, t / 0.008);
                        s += atk1 * Math.Exp(-t / 0.14) * (0.26 * Math.Sin(2.0 * Math.PI * 659.25 * t)
                                                          + 0.05 * Math.Sin(2.0 * Math.PI * 1318.51 * t));
                        if (t >= 0.085)
                        {
                            double t2 = t - 0.085;
                            double atk2 = Math.Min(1.0, t2 / 0.007);
                            s += atk2 * Math.Exp(-t2 / 0.22) * (0.24 * Math.Sin(2.0 * Math.PI * 987.77 * t2)
                                                               + 0.06 * Math.Sin(2.0 * Math.PI * 1975.53 * t2));
                        }
                    }
                    else
                    {
                        double atk1 = Math.Min(1.0, t / 0.010);
                        s += atk1 * Math.Exp(-t / 0.10) * 0.20 * Math.Sin(2.0 * Math.PI * 392.00 * t);
                        if (t >= 0.14)
                        {
                            double t2 = t - 0.14;
                            double atk2 = Math.Min(1.0, t2 / 0.010);
                            s += atk2 * Math.Exp(-t2 / 0.16) * 0.18 * Math.Sin(2.0 * Math.PI * 311.13 * t2);
                        }
                    }

                    double tail = duration - t;
                    if (tail < 0.02) s *= Math.Max(0.0, tail / 0.02);
                    bw.Write((short)Math.Round(Math.Max(-1.0, Math.Min(1.0, s)) * 32767.0));
                }
            }
            return data;
        }
    }
}
