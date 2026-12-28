using System.Collections.Generic;
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using WinForms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;
using DrawColor = System.Drawing.Color;

namespace VictusUtilities
{
    internal static class NativeMethods
    {
        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWMWCP_ROUND = 2;

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS { public int Left, Right, Top, Bottom; }

        [DllImport("dwmapi.dll")]
        public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

        [StructLayout(LayoutKind.Sequential)]
        public struct ACCENT_POLICY { public int AccentState, AccentFlags, GradientColor, AnimationId; }

        [StructLayout(LayoutKind.Sequential)]
        public struct WINDOWCOMPOSITIONATTRIBDATA { public int Attribute; public IntPtr Data; public int SizeOfData; }

        [DllImport("user32.dll")]
        public static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WINDOWCOMPOSITIONATTRIBDATA data);

        public const int WH_KEYBOARD_LL = 13;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_SYSKEYDOWN = 0x0104;
        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        [StructLayout(LayoutKind.Sequential)]
        public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

        [DllImport("user32.dll")]
        public static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        public static extern int SetStretchBltMode(IntPtr hdc, int mode);

        [DllImport("gdi32.dll")]
        public static extern bool StretchBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
            IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, int rop);

        [DllImport("kernel32.dll")]
        public static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

        [DllImport("psapi.dll")]
        public static extern bool EmptyWorkingSet(IntPtr hProcess);
    }

    internal static class AudioMeter
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int NotImpl1();
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioMeterInformation
        {
            int GetPeakValue(out float pfPeak);
        }

        private static IAudioMeterInformation _meter;

        public static float GetPeak()
        {
            try
            {
                if (_meter == null)
                {
                    var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                    IMMDevice device;
                    if ((enumerator.GetDefaultAudioEndpoint(0, 0, out device) == 0 ||
                         enumerator.GetDefaultAudioEndpoint(0, 1, out device) == 0) && device != null)
                    {
                        Guid iid = typeof(IAudioMeterInformation).GUID;
                        object obj;
                        if (device.Activate(ref iid, 23, IntPtr.Zero, out obj) == 0)
                            _meter = obj as IAudioMeterInformation;
                    }
                }
                if (_meter != null)
                {
                    float peak;
                    if (_meter.GetPeakValue(out peak) == 0) return peak;
                    _meter = null;
                }
            }
            catch { _meter = null; }
            return 0f;
        }
    }

    public class HpWmiController : IDisposable
    {
        private static readonly byte[] SignSecu = new byte[] { 0x53, 0x45, 0x43, 0x55 };
        private const uint CmdSystem = 0x20008;
        private const uint CmdLighting = 0x20009;

        private ManagementObject _wmiInstance;
        private ManagementClass _dataInClass;
        private ManagementBaseObject _cachedInData;
        private ManagementBaseObject _cachedInParams4;
        private readonly byte[] _writeTableBuf = new byte[128];

        public bool IsConnected { get; private set; }
        public string LastError { get; private set; }

        public bool Connect()
        {
            try
            {
                var scope = new ManagementScope(@"\\.\root\wmi");
                scope.Connect();
                var wmiClass = new ManagementClass(scope, new ManagementPath("hpqBIntM"), null);
                foreach (ManagementObject obj in wmiClass.GetInstances()) { _wmiInstance = obj; break; }
                if (_wmiInstance == null) { LastError = "hpqBIntM WMI instance not found."; IsConnected = false; return false; }
                _dataInClass = new ManagementClass(scope, new ManagementPath("hpqBDataIn"), null);
                IsConnected = true;
                LastError = "";
                return true;
            }
            catch (Exception ex) { LastError = ex.Message; IsConnected = false; return false; }
        }

        private byte[] InvokeBios(uint command, uint commandType, byte[] payload, int outputSize, out uint returnCode)
        {
            returnCode = 0xFFFFFFFF;
            if (!IsConnected && !Connect()) return null;
            string methodName = "hpqBIOSInt" + outputSize;
            try
            {
                if (_cachedInData == null) _cachedInData = _dataInClass.CreateInstance();
                _cachedInData["Sign"] = SignSecu;
                _cachedInData["Command"] = command;
                _cachedInData["CommandType"] = commandType;
                _cachedInData["Size"] = (uint)(payload != null ? payload.Length : 0);
                _cachedInData["hpqBData"] = payload ?? new byte[0];

                ManagementBaseObject inParams = (outputSize == 4 && _cachedInParams4 != null)
                    ? _cachedInParams4
                    : _wmiInstance.GetMethodParameters(methodName);
                if (outputSize == 4 && _cachedInParams4 == null) _cachedInParams4 = inParams;
                inParams["InData"] = _cachedInData;

                byte[] resultBytes = null;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        using (ManagementBaseObject outParams = _wmiInstance.InvokeMethod(methodName, inParams, null))
                        {
                            if (outParams != null)
                            {
                                using (var outData = outParams["OutData"] as ManagementBaseObject)
                                {
                                    if (outData != null)
                                    {
                                        returnCode = Convert.ToUInt32(outData["rwReturnCode"]);
                                        resultBytes = outData["Data"] as byte[];
                                    }
                                }
                            }
                        }
                        if (returnCode == 0 || returnCode == 3 || returnCode == 5 || returnCode == 6) break;
                    }
                    catch (Exception ex) { LastError = ex.Message; }
                    if (attempt < 2) Thread.Sleep(15);
                }
                if (outputSize != 4) inParams.Dispose();
                return resultBytes;
            }
            catch (Exception ex) { LastError = ex.Message; return null; }
        }

        public int GetKeyboardType(out uint returnCode)
        {
            byte[] data = InvokeBios(CmdSystem, 0x2B, new byte[] { 0, 0, 0, 0 }, 4, out returnCode);
            return (data != null && data.Length > 0 && returnCode == 0) ? data[0] : -1;
        }

        public double GetChassisTempCelsius()
        {
            uint rc;
            byte[] data = InvokeBios(CmdSystem, 0x23, new byte[] { 1, 0, 0, 0 }, 4, out rc);
            return (data != null && data.Length > 0 && rc == 0) ? data[0] : -1;
        }

        public byte[] ReadColorTable(out uint returnCode) { return InvokeBios(CmdLighting, 0x02, new byte[] { 0, 0, 0, 0 }, 128, out returnCode); }

        public bool WriteColorTable(byte[] table, out uint returnCode)
        {
            if (table == null || table.Length < 128) { returnCode = 5; return false; }
            Array.Copy(table, _writeTableBuf, 128);
            InvokeBios(CmdLighting, 0x03, _writeTableBuf, 4, out returnCode);
            return returnCode == 0;
        }

        public bool SetBacklightOn(bool on, out uint returnCode)
        {
            InvokeBios(CmdLighting, 0x05, new byte[] { (byte)(on ? 0xE4 : 0x64), 0, 0, 0 }, 4, out returnCode);
            return returnCode == 0;
        }


        // =========================================================
        // HP Battery Charge Mode (Query 0x2B) — Parsed from
        // kralonur/hp-charge-limit-rs & craftyderpysmall/hp-charge-limit-win
        // =========================================================
        private const uint CmdBattRead = 0x01;
        private const uint CmdBattWrite = 0x02;
        private const uint CmdTypeBattery = 0x2B;

        public int ReadBatteryChargeMode(out uint returnCode, out string hexBytes)
        {
            hexBytes = "--";
            byte[] data = InvokeBios(CmdBattRead, CmdTypeBattery, new byte[] { 0, 0, 0, 0 }, 4, out returnCode);
            if (data != null && data.Length > 0)
            {
                StringBuilder hb = new StringBuilder();
                int show = Math.Min(4, data.Length);
                for (int i = 0; i < show; i++)
                {
                    if (i > 0) hb.Append(' ');
                    hb.Append(data[i].ToString("X2"));
                }
                hexBytes = hb.ToString();
                if (returnCode == 0) return data[0];
            }
            return -1;
        }

        public bool WriteBatteryChargeMode(byte modeByte, out uint returnCode)
        {
            // modeByte: 0x00 = Auto, 0x03 = Hold (SBTC), 0x05 = Inhibit (SBIS)
            InvokeBios(CmdBattWrite, CmdTypeBattery, new byte[] { 0x00, modeByte, 0x00, 0x00 }, 4, out returnCode);
            return returnCode == 0;
        }

        public static string DecodeBatteryStateByte(int b)
        {
            if (b == 0) return "Auto (0x00)";
            if (b == 1) return "Charging (0x01)";
            if (b == 2) return "Discharge (0x02)";
            if (b == 3) return "Hold SBTC (0x03)";
            if (b == 4) return "Inhibit SBIS (0x04)";
            if (b < 0) return "Unknown";
            return "Raw 0x" + b.ToString("X2");
        }

        public bool SetAllZonesColor(byte[] baseTable, byte r, byte g, byte b, out uint returnCode)
        {
            if (baseTable != null && baseTable.Length >= 128) Array.Copy(baseTable, _writeTableBuf, 128);
            for (int z = 0; z < 4; z++)
            {
                int off = 25 + (z * 3);
                _writeTableBuf[off] = r; _writeTableBuf[off + 1] = g; _writeTableBuf[off + 2] = b;
            }
            InvokeBios(CmdLighting, 0x03, _writeTableBuf, 4, out returnCode);
            return returnCode == 0;
        }

        public void Dispose()
        {
            if (_cachedInParams4 != null) _cachedInParams4.Dispose();
            if (_cachedInData != null) _cachedInData.Dispose();
            if (_dataInClass != null) _dataInClass.Dispose();
            if (_wmiInstance != null) _wmiInstance.Dispose();
        }
    }

    // =========================================================
    // Headless Background Engine + Tray Host (~12-18 MB RAM)
    // =========================================================
    public class RgbEngine : IDisposable
    {
        public const string TaskName = "VictusUtilities";
        public const string AppVersion = "V4_10_17";
        public static readonly string[] ModeNames = new[]
        {
            "Random Color Pulse", "Smooth Random Morph", "Heartbeat Pulse",
            "Rainbow Spectrum", "Custom Palette Cycle", "Music Visualizer",
            "Screen Ambilight", "Keypress Flash", "Thermal Gauge",
            "Music Video Ambience", "Aurora Drift", "Cyberpunk Strobe",
            "Emerald Aurora", "Solar Flare", "Bioluminescent Tide",
            "Ember Drift", "Twilight Prism", "Plasma Arc"
        };
        public static readonly string[] ModeSubtitles = new[]
        {
            "Breathe & switch vibrant colors", "Continuous crossfade wave", "Double-beat random glow",
            "Full spectrum breathing", "Cycle your 2–3 chosen colors", "Live Windows audio reactive",
            "Mirrors display dominant hue", "Flares on every keystroke", "Live CPU / chassis temperature",
            "Screen ambilight + audio beat", "Northern lights emerald-violet", "Neon magenta & cyan pulse",
            "Lush northern lights green curtain", "Warm amber & gold flare spikes", "Oceanic teal & indigo swells",
            "Smoldering charcoal-orange glow", "Rose, lavender & midnight dusk", "Electric violet & ice-blue surge"
        };

        public readonly string ExePath;
        public readonly string ConfigPath;
        public readonly HpWmiController Wmi = new HpWmiController();

        private readonly Random _rng = new Random();
        private readonly WinForms.Timer _timer = new WinForms.Timer();
        private readonly WinForms.NotifyIcon _trayIcon;
        private readonly System.Drawing.Icon _trayIconOff;
        private readonly System.Drawing.Icon _trayIconOn;
        private readonly WinForms.ToolStripMenuItem _trayToggleItem;

        private IntPtr _hookId = IntPtr.Zero;
        private NativeMethods.LowLevelKeyboardProc _hookProc;
        private long _lastKeyTick = 0;
        private DateTime _lastOmenKeyUtc = DateTime.MinValue;
        private DateTime _lastOmenDebounceUtc = DateTime.MinValue;
        private ManagementEventWatcher _omenWatcher;

        public byte[] OriginalTable = null;
        public volatile bool IsRunning = false;
        public volatile bool IsSleeping = false;
        public volatile bool IsDimmed = false;
        public string HardwareWarning = "";

        // Settings
        public int ModeIndex = 0;
        public int[] ModeOrder = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17 };
        public int LockedModeIndex = -1;
        public int Speed = 8;
        public int MaxBright = 100;
        public int MinBright = 5;
        public DrawColor CycColor1 = DrawColor.FromArgb(255, 55, 95);
        public DrawColor CycColor2 = DrawColor.FromArgb(55, 235, 145);
        public DrawColor CycColor3 = DrawColor.FromArgb(165, 85, 255);
        public bool CycUseThree = true;
        public DrawColor KeyColor = DrawColor.FromArgb(110, 185, 255);
        public bool KeyRandom = false;
        public bool KeyRgbCycle = false;
        public bool CuratedShuffle = false;
        public int CuratedShuffleSecs = 30;
        private DateTime _lastShuffleUtc = DateTime.UtcNow;
        public DrawColor TempCoolColor = DrawColor.FromArgb(75, 195, 255);
        public DrawColor TempMidColor = DrawColor.FromArgb(255, 185, 45);
        public DrawColor TempHotColor = DrawColor.FromArgb(255, 55, 75);
        public int TempCoolVal = 45;
        public int TempHotVal = 80;
        public bool BatterySaver = true;
        public bool IdleSleep = false;
        public bool PatternColorLock = false;
        public DrawColor PatternLockColor = DrawColor.FromArgb(255, 55, 95);
        public bool AutoHideUi = false;
        public int AutoHideMins = 2;
        public int IdleMins = 5;
        public bool IdleDim = false;
        public int IdleDimMins = 1;

        // Battery Doctor Settings & Telemetry
        public bool BattLimiterEnabled = true;
        public bool BattBypassFull = false;
        public int BattStopPct = 80;
        public int BattStartPct = 75;
        public int BattOffMode = 0; // 0=Inhibit(SBIS), 1=Hold(SBTC), 2=Keep, 3=Auto
        public int BattOffMinPct = 40;
        public bool BattRestoreAutoOnExit = true;
        public bool BattManualOverride = false;
        public bool CleanupDoneOnBoot = false;

        public int BattPercent = 0;
        public bool BattAcOnline = true;
        public bool BattCharging = false;
        public bool BattDischarging = false;
        public double BattWatts = 0.0;
        public double BattVolts = 0.0;
        public int BattDesignedMWh = 0;
        public int BattFullMWh = 0;
        public int BattRemainingMWh = 0;
        public double BattHealthPct = 0.0;
        public int BattFwStateByte = -1;
        public string BattRawHex = "--";
        public string BattStatusLabel = "Initializing";
        public string BattBoardId = "--";
        public string SystemModel = "HP Victus";
        public string BattBiosVer = "--";
        public string BattLastLog = "Ready";
        private DateTime _lastBattPoll = DateTime.MinValue;
        private readonly WinForms.Timer _battTimer = new WinForms.Timer();
        private WinForms.ToolStripMenuItem _trayBypassItem;
        public event Action BatteryUpdated;

        // Live Frame State
        private double _phase = 0.0, _hue = 0.0, _audioSmooth = 0.0, _audioPeakEnv = 0.15;
        private DrawColor _currentColor = DrawColor.FromArgb(110, 145, 255);
        private DrawColor _nextColor = DrawColor.FromArgb(175, 95, 255);
        private int _customIdx = 0;
        private DateTime _lastTempRead = DateTime.MinValue;
        public double CachedTemp = 45.0;
        public byte TargetR = 38, TargetG = 40, TargetB = 46;
        private int _lastSentR = -1, _lastSentG = -1, _lastSentB = -1;

        private Bitmap _screenBmp;
        private Graphics _screenG;
        private readonly byte[] _screenBuf = new byte[32 * 18 * 4];
        private int _tickCount = 0;

        private readonly SynchronizationContext _mainSync;
        private Thread _wpfThread;
        private System.Windows.Threading.Dispatcher _wpfDispatcher;
        private readonly ManualResetEventSlim _wpfReady = new ManualResetEventSlim(false);
        private MainWindow _activeWindow;
        public event Action FrameUpdated;

        public RgbEngine(bool autoStart, bool startMinimized)
        {
            _mainSync = SynchronizationContext.Current ?? new WinForms.WindowsFormsSynchronizationContext();
            ExePath = Assembly.GetExecutingAssembly().Location;
            ConfigPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(ExePath), "victus_utilities.cfg");
            LoadConfig();
            ReadBatteryStaticInfo();

            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("Open Victus Utilities", null, delegate { OpenStudio(); });
            _trayToggleItem = new WinForms.ToolStripMenuItem("Start RGB", null, delegate { Toggle(); });
            menu.Items.Add(_trayToggleItem);
            _trayBypassItem = new WinForms.ToolStripMenuItem("Battery Bypass (100%)", null, delegate { ToggleBatteryBypass(); });
            menu.Items.Add(_trayBypassItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { WinForms.Application.Exit(); });

            _trayIconOff = GetAppIcon(ExePath);
            _trayIconOn = CreateVectorAppIcon(true);
            _trayIcon = new WinForms.NotifyIcon
            {
                Icon = _trayIconOff,
                Text = "Victus Utilities",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.DoubleClick += delegate { OpenStudio(); };

            _timer.Interval = 90;
            _timer.Tick += OnTick;

            _battTimer.Interval = 10000;
            _battTimer.Tick += delegate { PollBattery(false); };
            _battTimer.Start();
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
            Microsoft.Win32.SystemEvents.SessionEnding += OnSystemSessionEnding;
            PollBattery(true);

            _hookProc = HookCallback;
            _hookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _hookProc, NativeMethods.GetModuleHandle(null), 0);
            StartOmenKeyWatcher();

            if (autoStart) Start();
            if (!startMinimized) OpenStudio();
            else TrimMemory();
        }

        public static System.Drawing.Icon GetAppIcon(string exePath)
        {
            try
            {
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    var assoc = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
                    if (assoc != null) return assoc;
                }
            }
            catch { }
            return CreateVectorAppIcon(false);
        }

        public static System.Drawing.Icon CreateVectorAppIcon(bool isOn = false)
        {
            using (var bmp = new Bitmap(64, 64))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(DrawColor.Transparent);

                // Vector rendition of the Currents optical orb icon (pop-out orb)
                using (var path = new System.Drawing.Drawing2D.GraphicsPath())
                {
                    int r = 15;
                    path.AddArc(2, 2, r * 2, r * 2, 180, 90);
                    path.AddArc(60 - r * 2, 2, r * 2, r * 2, 270, 90);
                    path.AddArc(60 - r * 2, 60 - r * 2, r * 2, r * 2, 0, 90);
                    path.AddArc(2, 60 - r * 2, r * 2, r * 2, 90, 90);
                    path.CloseFigure();

                    using (var bg = new System.Drawing.Drawing2D.LinearGradientBrush(
                        new System.Drawing.Rectangle(2, 2, 60, 60),
                        DrawColor.FromArgb(255, 26, 28, 34),
                        DrawColor.FromArgb(255, 14, 15, 20), 45f))
                        g.FillPath(bg, path);

                    g.SetClip(path);
                    using (var linePen = new System.Drawing.Pen(DrawColor.FromArgb(65, 205, 212, 225), 1.0f))
                    {
                        for (int k = -3; k <= 3; k++)
                        {
                            if (k == 0) continue;
                            int off = k * 8;
                            g.DrawBezier(linePen, 2 + off, 2, 24 + off, 22, 40 + off, 42, 62 + off, 62);
                        }
                    }
                    using (var crimPen = new System.Drawing.Pen(DrawColor.FromArgb(215, 210, 55, 85), 2.6f))
                        g.DrawLine(crimPen, 4, 4, 60, 60);
                    g.ResetClip();

                    // Deep drop-shadow or green outer glow halo behind orb
                    using (var haloBrush = new SolidBrush(isOn ? DrawColor.FromArgb(135, 34, 240, 100) : DrawColor.FromArgb(150, 0, 0, 0)))
                        g.FillEllipse(haloBrush, 10, 10, 44, 44);

                    // Pop-out optical glass orb (40x40)
                    using (var orbPath = new System.Drawing.Drawing2D.GraphicsPath())
                    {
                        orbPath.AddEllipse(12, 12, 40, 40);
                        g.SetClip(orbPath);
                        using (var pgb = new System.Drawing.Drawing2D.PathGradientBrush(orbPath))
                        {
                            pgb.CenterPoint = new System.Drawing.PointF(24, 22);
                            pgb.CenterColor = isOn ? DrawColor.FromArgb(255, 130, 255, 165) : DrawColor.FromArgb(245, 155, 160, 175);
                            pgb.SurroundColors = new[] { isOn ? DrawColor.FromArgb(255, 18, 145, 55) : DrawColor.FromArgb(250, 24, 26, 34) };
                            g.FillEllipse(pgb, 12, 12, 40, 40);
                        }
                        using (var refrPen = new System.Drawing.Pen(isOn ? DrawColor.FromArgb(110, 220, 255, 230) : DrawColor.FromArgb(220, 220, 72, 92), 2.6f))
                            g.DrawBezier(refrPen, 20, 12, 29, 28, 36, 39, 45, 50);
                        using (var hi = new SolidBrush(DrawColor.FromArgb(isOn ? 165 : 115, 255, 255, 255)))
                            g.FillEllipse(hi, 18, 16, 14, 10);
                        g.ResetClip();
                        using (var orbRim = new System.Drawing.Pen(isOn ? DrawColor.FromArgb(240, 165, 255, 195) : DrawColor.FromArgb(220, 240, 244, 252), 1.6f))
                            g.DrawEllipse(orbRim, 12, 12, 40, 40);
                    }
                    using (var rim = new System.Drawing.Pen(DrawColor.FromArgb(115, 255, 255, 255), 1.2f))
                        g.DrawPath(rim, path);
                }

                return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(bmp.GetHicon()).Clone();
            }
        }

        public void ToggleStudio()
        {
            if (_activeWindow != null && _wpfDispatcher != null)
            {
                _wpfDispatcher.BeginInvoke(new Action(delegate
                {
                    if (_activeWindow != null) _activeWindow.Close();
                }));
                return;
            }
            OpenStudio();
        }

        public void OpenStudio()
        {
            if (_wpfThread == null)
            {
                _wpfThread = new Thread(delegate()
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs exArgs)
                    {
                        Program.LogCrash("WPF.DispatcherUnhandledException", exArgs.Exception);
                    };
                    _wpfDispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                    _wpfReady.Set();
                    app.Run();
                });
                _wpfThread.SetApartmentState(ApartmentState.STA);
                _wpfThread.IsBackground = true;
                _wpfThread.Start();
                _wpfReady.Wait();
            }

            _wpfDispatcher.BeginInvoke(new Action(delegate
            {
                if (_activeWindow != null)
                {
                    if (_activeWindow.WindowState == WindowState.Minimized) _activeWindow.WindowState = WindowState.Normal;
                    _activeWindow.Activate();
                    return;
                }
                _activeWindow = new MainWindow(this);
                _activeWindow.Closed += delegate { _activeWindow = null; TrimMemory(); };
                _activeWindow.Show();
                _activeWindow.Activate();
            }));
        }

        public void Toggle()
        {
            _mainSync.Post(delegate { if (IsRunning) Stop(); else Start(); }, null);
        }

        public bool Start()
        {
            if (!Wmi.IsConnected && !Wmi.Connect()) return false;
            uint rc;
            if (OriginalTable == null) OriginalTable = Wmi.ReadColorTable(out rc);
            uint rcKt;
            int kt = Wmi.GetKeyboardType(out rcKt);
            if (kt == 3) HardwareWarning = "Per-key USB RGB (not WMI)";
            else if (OriginalTable == null || OriginalTable.Length < 28) HardwareWarning = "No WMI RGB table detected";
            else HardwareWarning = "";
            Wmi.SetBacklightOn(true, out rc);
            _phase = 0.0;
            _lastSentR = -1;
            IsRunning = true;
            IsSleeping = false;
            IsDimmed = false;
            _trayToggleItem.Text = "Stop RGB";
            if (_trayIcon != null && _trayIconOn != null) _trayIcon.Icon = _trayIconOn;
            _timer.Start();
            var hStart = FrameUpdated;
            if (hStart != null) hStart();
            return true;
        }

        public void Stop()
        {
            _timer.Stop();
            IsRunning = false;
            _trayToggleItem.Text = "Start RGB";
            if (_trayIcon != null && _trayIconOff != null) _trayIcon.Icon = _trayIconOff;
            var hStop = FrameUpdated;
            if (hStop != null) hStop();
            if (OriginalTable != null && Wmi.IsConnected)
            {
                uint rc;
                Wmi.SetBacklightOn(true, out rc);
                Wmi.SetAllZonesColor(OriginalTable, TargetR, TargetG, TargetB, out rc);
            }
        }

        private void StartOmenKeyWatcher()
        {
            try
            {
                var scope = new ManagementScope(@"\\.\root\WMI");
                scope.Connect();
                var query = new WqlEventQuery("SELECT * FROM hpqBEvnt");
                _omenWatcher = new ManagementEventWatcher(scope, query);
                _omenWatcher.EventArrived += delegate(object s, EventArrivedEventArgs e)
                {
                    try
                    {
                        int evId = Convert.ToInt32(e.NewEvent["eventId"]);
                        int evData = Convert.ToInt32(e.NewEvent["eventData"]);
                        // HP OMEN key emits eventId=29, eventData=8613 (or 8615 on some boards)
                        if (evId == 29 && (evData == 8613 || evData == 8615))
                        {
                            DateTime now = DateTime.UtcNow;
                            if ((now - _lastOmenDebounceUtc).TotalMilliseconds >= 400.0)
                            {
                                _lastOmenDebounceUtc = now;
                                _lastOmenKeyUtc = now;
                            }
                        }
                    }
                    catch { }
                };
                _omenWatcher.Start();
            }
            catch { _omenWatcher = null; }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && (wParam == (IntPtr)NativeMethods.WM_KEYDOWN || wParam == (IntPtr)NativeMethods.WM_SYSKEYDOWN))
            {
                _lastKeyTick = Environment.TickCount;
                int vkCode = Marshal.ReadInt32(lParam);
                // Calculator key (VK_LAUNCH_APP2 = 0xB7) within 2.0s after OMEN key opens VictusUtilities
                if (vkCode == 0xB7 && (DateTime.UtcNow - _lastOmenKeyUtc).TotalMilliseconds <= 2000.0)
                {
                    _lastOmenKeyUtc = DateTime.MinValue;
                    _mainSync.Post(delegate { ToggleStudio(); }, null);
                    return (IntPtr)1;
                }
            }
            return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (IsRunning && CuratedShuffle && ModeIndex >= 10 && ModeIndex <= 17)
            {
                if ((DateTime.UtcNow - _lastShuffleUtc).TotalSeconds >= Math.Max(5, CuratedShuffleSecs))
                {
                    _lastShuffleUtc = DateTime.UtcNow;
                    int next = ModeIndex;
                    for (int t = 0; t < 8 && next == ModeIndex; t++) next = 10 + _rng.Next(8);
                    ModeIndex = next;
                }
            }
            if (IdleSleep || IdleDim)
            {
                var lii = new NativeMethods.LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.LASTINPUTINFO)) };
                if (NativeMethods.GetLastInputInfo(ref lii))
                {
                    uint idleMs = (uint)Environment.TickCount - lii.dwTime;
                    if (IdleSleep && idleMs > (uint)(IdleMins * 60000))
                    {
                        if (!IsSleeping) { uint rc; Wmi.SetBacklightOn(false, out rc); IsSleeping = true; IsDimmed = false; _timer.Interval = 500; if (_trayIcon != null && _trayIconOff != null) _trayIcon.Icon = _trayIconOff; var hSleep = FrameUpdated; if (hSleep != null) hSleep(); }
                        return;
                    }
                    else if (IsSleeping)
                    {
                        uint rc; Wmi.SetBacklightOn(true, out rc); IsSleeping = false; _timer.Interval = 90; if (_trayIcon != null && _trayIconOn != null) _trayIcon.Icon = _trayIconOn;
                    }

                    if (IdleDim && idleMs > (uint)(IdleDimMins * 60000))
                    {
                        if (!IsDimmed) { IsDimmed = true; _timer.Interval = 180; }
                    }
                    else if (IsDimmed)
                    {
                        IsDimmed = false; _timer.Interval = 90;
                    }
                }
            }
            else if (IsDimmed)
            {
                IsDimmed = false; _timer.Interval = 90;
            }

            double speed = Speed * 0.015;
            double minF = MinBright / 100.0;
            double maxF = Math.Max(minF + 0.05, MaxBright / 100.0);
            var pwr = WinForms.SystemInformation.PowerStatus;
            if (BatterySaver && pwr.PowerLineStatus == WinForms.PowerLineStatus.Offline && pwr.BatteryLifePercent <= 0.40f)
                maxF = Math.Min(maxF, 0.40);
            if (IsDimmed)
            {
                minF = Math.Min(minF, 0.05);
                maxF = Math.Min(maxF, 0.20);
            }

            DrawColor baseCol = _currentColor;
            double bright = 1.0;

            if (ModeIndex == 0)
            {
                double prevPhase = _phase;
                _phase += speed;
                if (_phase >= Math.PI * 2.0)
                {
                    _phase -= Math.PI * 2.0;
                    _currentColor = PatternColorLock ? PatternLockColor : _nextColor;
                    if (!PatternColorLock) _nextColor = PickRandomVibrantColor(_currentColor);
                }
                else if (prevPhase < Math.PI && _phase >= Math.PI && !PatternColorLock)
                {
                    _nextColor = PickRandomVibrantColor(_currentColor);
                }
                bright = minF + (maxF - minF) * (0.5 - 0.5 * Math.Cos(_phase));
                if (PatternColorLock)
                {
                    baseCol = PatternLockColor;
                }
                else
                {
                    // Smooth cross-fade across the valley so color shifts never stutter or snap
                    double tMix = 0.0;
                    double fadeWin = 0.85; // radians near 2*PI valley
                    if (_phase >= Math.PI * 2.0 - fadeWin)
                    {
                        double u = (_phase - (Math.PI * 2.0 - fadeWin)) / fadeWin;
                        tMix = u * u * (3.0 - 2.0 * u);
                    }
                    baseCol = LerpColor(_currentColor, _nextColor, tMix);
                }
            }
            else if (ModeIndex == 1)
            {
                _phase += speed * 0.65;
                if (_phase >= 1.0) { _phase -= 1.0; _currentColor = _nextColor; _nextColor = PickRandomVibrantColor(_currentColor); }
                baseCol = LerpColor(_currentColor, _nextColor, _phase);
                bright = minF + (maxF - minF) * (0.5 + 0.5 * Math.Sin(_phase * Math.PI * 2.0));
            }
            else if (ModeIndex == 2)
            {
                _phase += speed * 0.85;
                if (_phase >= 1.0)
                {
                    _phase -= 1.0;
                    _currentColor = PatternColorLock ? PatternLockColor : _nextColor;
                    if (!PatternColorLock) _nextColor = PickRandomVibrantColor(_currentColor);
                }
                double p = 0.0;
                if (_phase < 0.22) p = Math.Sin((_phase / 0.22) * Math.PI);
                else if (_phase >= 0.28 && _phase < 0.52) p = 0.8 * Math.Sin(((_phase - 0.28) / 0.24) * Math.PI);
                bright = minF + (maxF - minF) * p;
                if (PatternColorLock)
                {
                    baseCol = PatternLockColor;
                }
                else
                {
                    double tMix = 0.0;
                    if (_phase > 0.62)
                    {
                        double u = Math.Min(1.0, (_phase - 0.62) / 0.38);
                        tMix = u * u * (3.0 - 2.0 * u);
                    }
                    baseCol = LerpColor(_currentColor, _nextColor, tMix);
                }
            }
            else if (ModeIndex == 3)
            {
                _hue = (_hue + speed * 42.0) % 360.0;
                _phase = (_phase + speed) % (Math.PI * 2.0);
                bright = minF + (maxF - minF) * (0.5 + 0.5 * Math.Sin(_phase));
                baseCol = HsvToColor(_hue, 1.0, 1.0);
            }
            else if (ModeIndex == 4)
            {
                int count = CycUseThree ? 3 : 2;
                _phase += speed * 0.65;
                if (_phase >= 1.0) { _phase -= 1.0; _customIdx = (_customIdx + 1) % count; }
                int idxA = _customIdx % count, idxB = (_customIdx + 1) % count;
                DrawColor cA = (idxA == 0) ? CycColor1 : ((idxA == 1) ? CycColor2 : CycColor3);
                DrawColor cB = (idxB == 0) ? CycColor1 : ((idxB == 1) ? CycColor2 : CycColor3);
                baseCol = LerpColor(cA, cB, _phase);
                bright = minF + (maxF - minF) * (0.5 + 0.5 * Math.Sin(_phase * Math.PI * 2.0));
            }
            else if (ModeIndex == 5)
            {
                float peak = AudioMeter.GetPeak();
                _audioPeakEnv = Math.Max(0.05, Math.Max(peak, _audioPeakEnv * 0.985));
                double norm = Math.Min(1.0, peak / _audioPeakEnv);
                double prevSmooth = _audioSmooth;
                _audioSmooth = _audioSmooth * 0.35 + norm * 0.65;
                if (!PatternColorLock && norm - prevSmooth > 0.22 && _phase > 0.20) { _currentColor = PickRandomVibrantColor(_currentColor); _phase = 0; }
                _phase += 0.09;
                bright = minF + (maxF - minF) * _audioSmooth;
                baseCol = PatternColorLock ? PatternLockColor : _currentColor;
            }
            else if (ModeIndex == 6)
            {
                _currentColor = LerpColor(_currentColor, SampleScreenColor(), 0.35);
                baseCol = _currentColor;
                bright = maxF;
            }
            else if (ModeIndex == 7)
            {
                long sinceKey = Environment.TickCount - _lastKeyTick;
if (KeyRgbCycle) { _hue = (_hue + (0.6 + Speed * 0.35)) % 360.0; }
                else if (sinceKey < 100 && KeyRandom) KeyColor = PickRandomVibrantColor(KeyColor);
                double decay = Math.Max(0.0, 1.0 - (sinceKey / 700.0));
                bright = minF + (maxF - minF) * decay;
                baseCol = KeyRgbCycle ? HsvToColor(_hue, 1.0, 1.0) : KeyColor;
            }
            else if (ModeIndex == 8)
            {
                if ((DateTime.Now - _lastTempRead).TotalSeconds >= 2.0) { CachedTemp = ReadCpuOrChassisTemp(); _lastTempRead = DateTime.Now; }
                double cool = TempCoolVal;
                double hot = Math.Max(cool + 5, TempHotVal);
                double mid = (cool + hot) / 2.0;
                if (CachedTemp <= cool) baseCol = TempCoolColor;
                else if (CachedTemp >= hot) baseCol = TempHotColor;
                else if (CachedTemp < mid) baseCol = LerpColor(TempCoolColor, TempMidColor, (CachedTemp - cool) / (mid - cool));
                else baseCol = LerpColor(TempMidColor, TempHotColor, (CachedTemp - mid) / (hot - mid));

                if (CachedTemp >= hot) { _phase = (_phase + speed * 1.4) % (Math.PI * 2.0); bright = minF + (maxF - minF) * (0.5 + 0.5 * Math.Sin(_phase)); }
                else bright = maxF;
            }
            else if (ModeIndex == 9)
            {
                // Music Video Ambience: Screen Ambilight hue + live audio reactive pulse
                _currentColor = LerpColor(_currentColor, SampleScreenColor(), 0.35);
                float peak = AudioMeter.GetPeak();
                _audioPeakEnv = Math.Max(0.05, Math.Max(peak, _audioPeakEnv * 0.985));
                double norm = Math.Min(1.0, peak / _audioPeakEnv);
                _audioSmooth = _audioSmooth * 0.35 + norm * 0.65;
                baseCol = _currentColor;
                bright = minF + (maxF - minF) * Math.Min(1.0, 0.25 + _audioSmooth * 0.85);
            }
            else if (ModeIndex == 10)
            {
                // Aurora Drift: emerald-cyan-violet wave
                _phase = (_phase + speed * 0.7) % (Math.PI * 2.0);
                double auroraHue = 215.0 + 65.0 * Math.Sin(_phase * 0.5);
                baseCol = HsvToColor(auroraHue, 0.92, 1.0);
                bright = minF + (maxF - minF) * (0.55 + 0.45 * Math.Sin(_phase * 1.3));
            }
            else if (ModeIndex == 11)
            {
                // Cyberpunk Strobe: rhythmic magenta / cyan / ultraviolet
                _phase += speed * 1.1;
                if (_phase >= 1.0) { _phase -= 1.0; _customIdx = (_customIdx + 1) % 3; }
                DrawColor cCur = (_customIdx == 0) ? DrawColor.FromArgb(255, 42, 133) : ((_customIdx == 1) ? DrawColor.FromArgb(0, 229, 255) : DrawColor.FromArgb(138, 43, 255));
                int nextIdx = (_customIdx + 1) % 3;
                DrawColor cNxt = (nextIdx == 0) ? DrawColor.FromArgb(255, 42, 133) : ((nextIdx == 1) ? DrawColor.FromArgb(0, 229, 255) : DrawColor.FromArgb(138, 43, 255));
                double tMix = (_phase > 0.72) ? ((_phase - 0.72) / 0.28) : 0.0;
                tMix = tMix * tMix * (3.0 - 2.0 * tMix);
                baseCol = LerpColor(cCur, cNxt, tMix);
                double decay = Math.Max(0.0, 1.0 - _phase * 0.85);
                bright = minF + (maxF - minF) * (decay * decay);
            }
            else if (ModeIndex == 12)
            {
                // Emerald Aurora: lush northern-lights green curtain
                _phase = (_phase + speed * 0.65) % (Math.PI * 2.0);
                double gHue = 142.0 + 26.0 * Math.Sin(_phase * 0.7) + 10.0 * Math.Cos(_phase * 1.5);
                baseCol = HsvToColor(gHue, 0.90, 1.0);
                bright = minF + (maxF - minF) * (0.50 + 0.35 * Math.Sin(_phase) + 0.15 * Math.Sin(_phase * 2.3));
            }
            else if (ModeIndex == 13)
            {
                // Solar Flare: warm amber-crimson with bright gold flare spikes
                _phase = (_phase + speed * 0.9) % (Math.PI * 2.0);
                double flare = Math.Pow(Math.Max(0.0, Math.Sin(_phase * 1.5)), 6.0);
                baseCol = LerpColor(DrawColor.FromArgb(255, 75, 25), DrawColor.FromArgb(255, 225, 130), flare);
                bright = minF + (maxF - minF) * Math.Min(1.0, 0.45 + 0.25 * Math.Sin(_phase) + 0.45 * flare);
            }
            else if (ModeIndex == 14)
            {
                // Bioluminescent Tide: oceanic teal & deep-indigo swells
                _phase = (_phase + speed * 0.55) % (Math.PI * 2.0);
                double swell = Math.Pow(0.5 + 0.5 * Math.Sin(_phase), 1.6);
                baseCol = LerpColor(DrawColor.FromArgb(30, 55, 165), DrawColor.FromArgb(20, 240, 200), swell);
                bright = minF + (maxF - minF) * (0.20 + 0.80 * swell);
            }
            else if (ModeIndex == 15)
            {
                // Ember Drift: smoldering charcoal-orange with organic crackle
                _phase = (_phase + speed * 0.8) % (Math.PI * 2.0);
                double crackle = 0.5 + 0.3 * Math.Sin(_phase * 3.1) + 0.2 * Math.Cos(_phase * 5.7);
                baseCol = LerpColor(DrawColor.FromArgb(145, 32, 8), DrawColor.FromArgb(255, 120, 20), crackle);
                bright = minF + (maxF - minF) * (0.25 + 0.55 * crackle);
            }
            else if (ModeIndex == 16)
            {
                // Twilight Prism: rose, lavender & midnight-blue dusk
                _phase = (_phase + speed * 0.5) % (Math.PI * 2.0);
                double tHue = 285.0 + 50.0 * Math.Sin(_phase * 0.6);
                baseCol = HsvToColor(tHue, 0.82, 1.0);
                bright = minF + (maxF - minF) * (0.48 + 0.40 * Math.Sin(_phase));
            }
            else
            {
                // Plasma Arc: electric violet & ice-blue surges
                _phase = (_phase + speed * 1.25) % (Math.PI * 2.0);
                double arc = 0.5 + 0.5 * Math.Sin(_phase * 2.0);
                baseCol = LerpColor(DrawColor.FromArgb(130, 45, 255), DrawColor.FromArgb(115, 225, 255), arc);
                bright = minF + (maxF - minF) * (0.35 + 0.65 * Math.Pow(arc, 1.4));
            }

            TargetR = (byte)Math.Max(0, Math.Min(255, Math.Round(baseCol.R * bright)));
            TargetG = (byte)Math.Max(0, Math.Min(255, Math.Round(baseCol.G * bright)));
            TargetB = (byte)Math.Max(0, Math.Min(255, Math.Round(baseCol.B * bright)));

            if (TargetR != _lastSentR || TargetG != _lastSentG || TargetB != _lastSentB)
            {
                _lastSentR = TargetR; _lastSentG = TargetG; _lastSentB = TargetB;
                uint rcW;
                Wmi.SetAllZonesColor(OriginalTable, TargetR, TargetG, TargetB, out rcW);
            }

            var handler = FrameUpdated;
            if (handler != null) handler();

            if (ModeIndex != 6 && ModeIndex != 9 && _screenBmp != null)
            {
                _screenG.Dispose(); _screenG = null;
                _screenBmp.Dispose(); _screenBmp = null;
            }

            if (++_tickCount >= 500)
            {
                _tickCount = 0;
                if (_activeWindow == null)
                {
                    GC.Collect(2, GCCollectionMode.Optimized, false);
                    IntPtr hProc = Process.GetCurrentProcess().Handle;
                    NativeMethods.SetProcessWorkingSetSize(hProc, (IntPtr)(-1), (IntPtr)(-1));
                    NativeMethods.EmptyWorkingSet(hProc);
                }
            }
        }

        private DrawColor SampleScreenColor()
        {
            IntPtr hdcSrc = IntPtr.Zero;
            try
            {
                var bounds = WinForms.Screen.PrimaryScreen.Bounds;
                hdcSrc = NativeMethods.GetDC(IntPtr.Zero);
                if (_screenBmp == null) { _screenBmp = new Bitmap(32, 18); _screenG = Graphics.FromImage(_screenBmp); }
                IntPtr hdcDest = _screenG.GetHdc();
                NativeMethods.SetStretchBltMode(hdcDest, 4);
                int cropW = (int)(bounds.Width * 0.42);
                int cropH = (int)(bounds.Height * 0.65);
                int cropX = bounds.X + (bounds.Width - cropW) / 2;
                int cropY = bounds.Y + (bounds.Height - cropH) / 2;
                NativeMethods.StretchBlt(hdcDest, 0, 0, 32, 18, hdcSrc, cropX, cropY, cropW, cropH, 0x00CC0020);
                _screenG.ReleaseHdc(hdcDest);

                var rect = new System.Drawing.Rectangle(0, 0, 32, 18);
                var bmpData = _screenBmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                Marshal.Copy(bmpData.Scan0, _screenBuf, 0, _screenBuf.Length);
                _screenBmp.UnlockBits(bmpData);

                double rSum = 0, gSum = 0, bSum = 0, wSum = 0;
                for (int i = 0; i < _screenBuf.Length; i += 4)
                {
                    byte b = _screenBuf[i], g = _screenBuf[i + 1], r = _screenBuf[i + 2];
                    int max = r > g ? (r > b ? r : b) : (g > b ? g : b);
                    int min = r < g ? (r < b ? r : b) : (g < b ? g : b);
                    double sat = (max == 0) ? 0.0 : (double)(max - min) / max;
                    double w = 0.25 + sat * 2.5;
                    rSum += r * w; gSum += g * w; bSum += b * w; wSum += w;
                }
                DrawColor avg = DrawColor.FromArgb((int)Math.Min(255, rSum / wSum), (int)Math.Min(255, gSum / wSum), (int)Math.Min(255, bSum / wSum));
                return HsvToColor(avg.GetHue(), Math.Min(1.0, avg.GetSaturation() * 1.45), Math.Max(0.35, avg.GetBrightness()));
            }
            catch { return _currentColor; }
            finally { if (hdcSrc != IntPtr.Zero) NativeMethods.ReleaseDC(IntPtr.Zero, hdcSrc); }
        }

        private double ReadCpuOrChassisTemp()
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"))
                {
                    double maxC = -1;
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        double c = (Convert.ToDouble(obj["CurrentTemperature"]) / 10.0) - 273.15;
                        if (c > maxC && c < 120) maxC = c;
                    }
                    if (maxC > 0) return maxC;
                }
            }
            catch { }
            double chassis = Wmi.GetChassisTempCelsius();
            return (chassis > 0 && chassis < 120) ? chassis : 45.0;
        }

        private DrawColor PickRandomVibrantColor(DrawColor? avoid = null)
        {
            double h = _rng.NextDouble() * 360.0;
            if (avoid.HasValue)
            {
                double prevH = avoid.Value.GetHue();
                if (Math.Abs(h - prevH) < 55.0) h = (prevH + 90.0 + _rng.NextDouble() * 180.0) % 360.0;
            }
            return HsvToColor(h, 0.90 + _rng.NextDouble() * 0.10, 1.0);
        }

        private static DrawColor LerpColor(DrawColor a, DrawColor b, double t)
        {
            t = Math.Max(0.0, Math.Min(1.0, t));
            return DrawColor.FromArgb((int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        private static DrawColor HsvToColor(double h, double s, double v)
        {
            int hi = Convert.ToInt32(Math.Floor(h / 60.0)) % 6;
            double f = h / 60.0 - Math.Floor(h / 60.0);
            v *= 255.0;
            int vI = Convert.ToInt32(v), p = Convert.ToInt32(v * (1 - s)), q = Convert.ToInt32(v * (1 - f * s)), t = Convert.ToInt32(v * (1 - (1 - f) * s));
            switch (hi)
            {
                case 0: return DrawColor.FromArgb(vI, t, p);
                case 1: return DrawColor.FromArgb(q, vI, p);
                case 2: return DrawColor.FromArgb(p, vI, t);
                case 3: return DrawColor.FromArgb(p, q, vI);
                case 4: return DrawColor.FromArgb(t, p, vI);
                default: return DrawColor.FromArgb(vI, p, q);
            }
        }

        public static bool IsOhmanRunning()
        {
            try
            {
                return Process.GetProcessesByName("Ohman").Length > 0
                    || Process.GetProcessesByName("ohman").Length > 0;
            }
            catch { return false; }
        }


        private static string FormatShortModelName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "HP Victus";
            string s = raw.Trim();
            s = s.Replace("Victus by HP Gaming Laptop ", "Victus ");
            s = s.Replace("Victus by HP Laptop ", "Victus ");
            s = s.Replace("HP Victus Gaming Laptop ", "Victus ");
            s = s.Replace("OMEN by HP Gaming Laptop ", "OMEN ");
            s = s.Replace("OMEN by HP Laptop ", "OMEN ");
            return string.IsNullOrEmpty(s) ? "HP Victus" : s;
        }

        private void ReadBatteryStaticInfo()
        {
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Model FROM Win32_ComputerSystem"))
                    foreach (ManagementObject o in s.Get()) { object m = o["Model"]; if (m != null) SystemModel = FormatShortModelName(m.ToString()); o.Dispose(); break; }
            }
            catch { }
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Product FROM Win32_BaseBoard"))
                    foreach (ManagementObject o in s.Get()) { object p = o["Product"]; if (p != null) BattBoardId = p.ToString().Trim(); o.Dispose(); break; }
            }
            catch { }
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion FROM Win32_BIOS"))
                    foreach (ManagementObject o in s.Get()) { object b = o["SMBIOSBIOSVersion"]; if (b != null) BattBiosVer = b.ToString().Trim(); o.Dispose(); break; }
            }
            catch { }
            try
            {
                using (var s = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT DesignedCapacity FROM BatteryStaticData"))
                    foreach (ManagementObject o in s.Get()) { if (o["DesignedCapacity"] != null) BattDesignedMWh = Convert.ToInt32(o["DesignedCapacity"]); o.Dispose(); break; }
            }
            catch { }
            try
            {
                using (var s = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity"))
                    foreach (ManagementObject o in s.Get()) { if (o["FullChargedCapacity"] != null) BattFullMWh = Convert.ToInt32(o["FullChargedCapacity"]); o.Dispose(); break; }
            }
            catch { }
            if (BattDesignedMWh > 0 && BattFullMWh > 0)
                BattHealthPct = Math.Min(100.0, (BattFullMWh * 100.0) / BattDesignedMWh);
        }

        private void OnSystemPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend) ApplyBatteryOffMode("Standby");
            else if (e.Mode == Microsoft.Win32.PowerModes.Resume) _mainSync.Post(delegate { PollBattery(true); }, null);
        }

        private void OnSystemSessionEnding(object sender, Microsoft.Win32.SessionEndingEventArgs e)
        {
            ApplyBatteryOffMode("Shutdown");
        }

        private void ApplyBatteryOffMode(string reason)
        {
            if (!BattLimiterEnabled || BattBypassFull) return;
            if (BattPercent < BattOffMinPct)
            {
                SetBatteryHardwareMode(0x00, reason + " low-batt");
                return;
            }
            if (BattOffMode == 0) SetBatteryHardwareMode(0x05, reason + " off-inhibit");
            else if (BattOffMode == 1) SetBatteryHardwareMode(0x03, reason + " off-hold");
            else if (BattOffMode == 3) SetBatteryHardwareMode(0x00, reason + " off-auto");
        }

        public void ToggleBatteryBypass()
        {
            BattBypassFull = !BattBypassFull;
            BattManualOverride = false;
            SaveConfig();
            BattLastLog = BattBypassFull ? "Bypass ON -> charging to 100%" : "Bypass OFF -> limit " + BattStopPct + "%";
            PollBattery(true);
        }

        public void ForceBatteryMode(byte modeByte, string label)
        {
            BattManualOverride = true;
            SetBatteryHardwareMode(modeByte, "manual " + label);
            PollBattery(true);
        }

        public void ResumeAutoBatteryLoop()
        {
            BattManualOverride = false;
            BattBypassFull = false;
            BattLimiterEnabled = true;
            SaveConfig();
            BattLastLog = "Auto loop resumed (" + BattStartPct + "%–" + BattStopPct + "%)";
            PollBattery(true);
        }

        private void SetBatteryHardwareMode(byte modeByte, string reason)
        {
            uint rc;
            bool ok = Wmi.WriteBatteryChargeMode(modeByte, out rc);
            BattLastLog = string.Format("Write 0x{0:X2} ({1}): {2}", modeByte, reason, ok ? "OK" : "rc=" + rc);
        }

        public void PollBattery(bool force)
        {
            if (!force && (DateTime.UtcNow - _lastBattPoll).TotalSeconds < 2.0) return;
            _lastBattPoll = DateTime.UtcNow;

            try
            {
                WinForms.PowerStatus ps = WinForms.SystemInformation.PowerStatus;
                BattAcOnline = (ps.PowerLineStatus == WinForms.PowerLineStatus.Online);
                BattPercent = Math.Max(0, Math.Min(100, (int)Math.Round(ps.BatteryLifePercent * 100.0)));
            }
            catch { }

            try
            {
                int chgMw = 0, disMw = 0, mv = 0;
                using (var s = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT * FROM BatteryStatus"))
                {
                    foreach (ManagementObject o in s.Get())
                    {
                        if (o["PowerOnline"] != null) BattAcOnline = Convert.ToBoolean(o["PowerOnline"]);
                        if (o["Charging"] != null) BattCharging = Convert.ToBoolean(o["Charging"]);
                        if (o["Discharging"] != null) BattDischarging = Convert.ToBoolean(o["Discharging"]);
                        if (o["RemainingCapacity"] != null) BattRemainingMWh = Convert.ToInt32(o["RemainingCapacity"]);
                        if (o["ChargeRate"] != null) chgMw = Convert.ToInt32(o["ChargeRate"]);
                        if (o["DischargeRate"] != null) disMw = Convert.ToInt32(o["DischargeRate"]);
                        if (o["Voltage"] != null) mv = Convert.ToInt32(o["Voltage"]);
                        o.Dispose();
                        break;
                    }
                }
                if (BattFullMWh > 0 && BattRemainingMWh > 0)
                {
                    int pct = (BattRemainingMWh * 100) / BattFullMWh;
                    if (pct >= 0 && pct <= 100) BattPercent = pct;
                }
                BattVolts = mv > 0 ? mv / 1000.0 : 0.0;
                if (BattCharging && chgMw > 0) BattWatts = chgMw / 1000.0;
                else if (BattDischarging && disMw > 0) BattWatts = -(disMw / 1000.0);
                else BattWatts = 0.0;
            }
            catch { }

            uint rc;
            string hex;
            BattFwStateByte = Wmi.ReadBatteryChargeMode(out rc, out hex);
            BattRawHex = hex;

            if (!BattManualOverride)
            {
                if (!BattLimiterEnabled)
                {
                    BattStatusLabel = BattAcOnline ? "Limiter Off" : "On Battery";
                    if (BattFwStateByte == 3 || BattFwStateByte == 4) SetBatteryHardwareMode(0x00, "limiter off");
                }
                else if (BattBypassFull)
                {
                    BattStatusLabel = BattAcOnline ? (BattPercent >= 100 ? "Full (Bypass)" : "Bypass · 100%") : "On Battery";
                    if (BattFwStateByte == 3 || BattFwStateByte == 4) SetBatteryHardwareMode(0x00, "bypass");
                }
                else if (!BattAcOnline)
                {
                    BattStatusLabel = "On Battery";
                }
                else
                {
                    if (BattPercent >= BattStopPct)
                    {
                        BattStatusLabel = "Limited · AC";
                        if (BattFwStateByte != 4) SetBatteryHardwareMode(0x05, "reached " + BattPercent + "%");
                    }
                    else if (BattPercent <= BattStartPct)
                    {
                        BattStatusLabel = "Charging";
                        if (BattFwStateByte == 3 || BattFwStateByte == 4) SetBatteryHardwareMode(0x00, "below " + BattStartPct + "%");
                    }
                    else
                    {
                        BattStatusLabel = (BattFwStateByte == 4 || BattFwStateByte == 3)
                            ? "Holding · AC"
                            : (BattCharging ? "Charging" : "Idle · AC");
                    }
                }
            }
            else
            {
                BattStatusLabel = "Manual · " + HpWmiController.DecodeBatteryStateByte(BattFwStateByte);
            }

            if (_trayBypassItem != null)
                _trayBypassItem.Text = BattBypassFull ? "Resume Battery Limit (" + BattStopPct + "%)" : "Battery Bypass (100%)";

            Action cb = BatteryUpdated;
            if (cb != null) cb();
        }

        public void LoadConfig()
        {
            try
            {
                if (!File.Exists(ConfigPath)) return;
                foreach (string line in File.ReadAllLines(ConfigPath))
                {
                    var p = line.Split('=');
                    if (p.Length != 2) continue;
                    int val;
                    switch (p[0])
                    {
                        case "mode": if (int.TryParse(p[1], out val) && val >= 0 && val < ModeNames.Length) ModeIndex = val; break;
                        case "lockedMode": if (int.TryParse(p[1], out val) && val >= -1 && val < ModeNames.Length) LockedModeIndex = val; break;
                        case "speed": if (int.TryParse(p[1], out val)) Speed = val; break;
                        case "maxBright": if (int.TryParse(p[1], out val)) MaxBright = val; break;
                        case "minBright": if (int.TryParse(p[1], out val)) MinBright = val; break;
                        case "cyc1": CycColor1 = ColorTranslator.FromHtml(p[1]); break;
                        case "cyc2": CycColor2 = ColorTranslator.FromHtml(p[1]); break;
                        case "cyc3": CycColor3 = ColorTranslator.FromHtml(p[1]); break;
                        case "cyc3on": CycUseThree = (p[1] == "1"); break;
                        case "keyCol": KeyColor = ColorTranslator.FromHtml(p[1]); break;
                        case "keyRnd": KeyRandom = (p[1] == "1"); break;
                        case "keyRgbCycle": KeyRgbCycle = (p[1] == "1"); break;
                        case "curatedShuffle": CuratedShuffle = (p[1] == "1"); break;
                        case "curatedShuffleSecs": if (int.TryParse(p[1], out val)) CuratedShuffleSecs = Math.Max(5, Math.Min(300, val)); break;
                        case "tCool": TempCoolColor = ColorTranslator.FromHtml(p[1]); break;
                        case "tMid": TempMidColor = ColorTranslator.FromHtml(p[1]); break;
                        case "tHot": TempHotColor = ColorTranslator.FromHtml(p[1]); break;
                        case "tCoolV": if (int.TryParse(p[1], out val)) TempCoolVal = val; break;
                        case "tHotV": if (int.TryParse(p[1], out val)) TempHotVal = val; break;
                        case "batSave": BatterySaver = (p[1] == "1"); break;
                        case "idleOn": IdleSleep = (p[1] == "1"); break;
                        case "idleMin": if (int.TryParse(p[1], out val)) IdleMins = val; break;
                        case "idleDimOn": IdleDim = (p[1] == "1"); break;
                        case "idleDimMin": if (int.TryParse(p[1], out val) && val >= 1 && val <= 15) IdleDimMins = val; break;
                        case "patLock": PatternColorLock = (p[1] == "1"); break;
                        case "patCol": PatternLockColor = ColorTranslator.FromHtml(p[1]); break;
                        case "autoHideOn": AutoHideUi = (p[1] == "1"); break;
                        case "autoHideMin": if (int.TryParse(p[1], out val) && val >= 1 && val <= 15) AutoHideMins = val; break;
                        case "modeOrder":
                            var parts = p[1].Split(',');
                            var list = new System.Collections.Generic.List<int>();
                            foreach (var s in parts) { int idx; if (int.TryParse(s, out idx) && idx >= 0 && idx < ModeNames.Length && !list.Contains(idx)) list.Add(idx); }
                            for (int m = 0; m < ModeNames.Length; m++) if (!list.Contains(m)) list.Add(m);
                            if (list.Count == ModeNames.Length) ModeOrder = list.ToArray();
                            break;
                    }
                }
            }
            catch { }
            if (LockedModeIndex >= 0 && LockedModeIndex < ModeNames.Length)
                ModeIndex = LockedModeIndex;
        }

        public void SaveConfig()
        {
            try
            {
                File.WriteAllLines(ConfigPath, new[]
                {
                    "mode=" + ModeIndex, "lockedMode=" + LockedModeIndex, "speed=" + Speed, "maxBright=" + MaxBright, "minBright=" + MinBright,
                    "cyc1=" + ColorTranslator.ToHtml(CycColor1), "cyc2=" + ColorTranslator.ToHtml(CycColor2),
                    "cyc3=" + ColorTranslator.ToHtml(CycColor3), "cyc3on=" + (CycUseThree ? "1" : "0"),
                    "keyCol=" + ColorTranslator.ToHtml(KeyColor), "keyRnd=" + (KeyRandom ? "1" : "0"), "keyRgbCycle=" + (KeyRgbCycle ? "1" : "0"), "curatedShuffle=" + (CuratedShuffle ? "1" : "0"), "curatedShuffleSecs=" + CuratedShuffleSecs,
                    "tCool=" + ColorTranslator.ToHtml(TempCoolColor), "tMid=" + ColorTranslator.ToHtml(TempMidColor),
                    "tHot=" + ColorTranslator.ToHtml(TempHotColor), "tCoolV=" + TempCoolVal, "tHotV=" + TempHotVal,
                    "batSave=" + (BatterySaver ? "1" : "0"), "idleOn=" + (IdleSleep ? "1" : "0"), "idleMin=" + IdleMins,
                    "idleDimOn=" + (IdleDim ? "1" : "0"), "idleDimMin=" + IdleDimMins,
                    "patLock=" + (PatternColorLock ? "1" : "0"), "patCol=" + ColorTranslator.ToHtml(PatternLockColor),
                    "autoHideOn=" + (AutoHideUi ? "1" : "0"), "autoHideMin=" + AutoHideMins,
                    "modeOrder=" + string.Join(",", Array.ConvertAll(ModeOrder, delegate(int x) { return x.ToString(); }))
                });
            }
            catch { }
        }

        public static void TrimMemory()
        {
            try
            {
                GC.Collect(2, GCCollectionMode.Forced, true);
                GC.WaitForPendingFinalizers();
                IntPtr hProc = Process.GetCurrentProcess().Handle;
                NativeMethods.SetProcessWorkingSetSize(hProc, (IntPtr)(-1), (IntPtr)(-1));
                NativeMethods.EmptyWorkingSet(hProc);
            }
            catch { }
        }

        public void Dispose()
        {
            if (_wpfDispatcher != null) { try { _wpfDispatcher.InvokeShutdown(); } catch { } }
            if (_hookId != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(_hookId);
            try { if (_omenWatcher != null) { _omenWatcher.Stop(); _omenWatcher.Dispose(); _omenWatcher = null; } } catch { }
            try { _battTimer.Stop(); _battTimer.Dispose(); } catch { }
            Microsoft.Win32.SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged;
            Microsoft.Win32.SystemEvents.SessionEnding -= OnSystemSessionEnding;
            if (BattRestoreAutoOnExit && Wmi.IsConnected) { uint _brc; Wmi.WriteBatteryChargeMode(0x00, out _brc); }
            Stop();
            if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
            if (_trayIconOff != null) _trayIconOff.Dispose();
            if (_trayIconOn != null) _trayIconOn.Dispose();
            if (_screenG != null) _screenG.Dispose();
            if (_screenBmp != null) _screenBmp.Dispose();
            Wmi.Dispose();
        }
    }

    // =========================================================
    // Custom Liquid Glass Color Picker Dialog
    // =========================================================
    public class GlassColorPicker : Window
    {
        public DrawColor SelectedColor { get; private set; }
        public bool Confirmed { get; private set; }

        private double _hue = 0, _sat = 1, _val = 1;
        private Border _svPad, _svThumb, _hueBar, _hueThumb, _swatchPreview;
        private System.Windows.Controls.TextBox _hexBox;
        private bool _updatingHex = false, _dragSv = false, _dragHue = false;

        public GlassColorPicker(DrawColor initial, Window owner)
        {
            SelectedColor = initial;
            Owner = owner;
            Width = 310;
            Height = 395;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = System.Windows.Media.Brushes.Transparent;
            ShowInTaskbar = false;

            var chrome = new System.Windows.Shell.WindowChrome { CaptionHeight = 0, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false };
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, chrome);
            SourceInitialized += OnInit;

            RgbToHsv(initial, out _hue, out _sat, out _val);
            BuildUI();
            UpdateFromHsv();
        }

        private void OnInit(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            var src = HwndSource.FromHwnd(hwnd);
            if (src != null && src.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
            var margins = new NativeMethods.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            NativeMethods.DwmExtendFrameIntoClientArea(hwnd, ref margins);
            int dark = 1; NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4);
            int round = NativeMethods.DWMWCP_ROUND; NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);
            var accent = new NativeMethods.ACCENT_POLICY { AccentState = 4, AccentFlags = 2, GradientColor = unchecked((int)0x40121622) };
            int size = Marshal.SizeOf(accent); IntPtr ptr = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new NativeMethods.WINDOWCOMPOSITIONATTRIBDATA { Attribute = 19, Data = ptr, SizeOfData = size };
            NativeMethods.SetWindowCompositionAttribute(hwnd, ref data);
            Marshal.FreeHGlobal(ptr);
            if (src != null) src.AddHook(WndProc);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_NCCALCSIZE = 0x0083;
            const int WM_SIZING = 0x0214;
            if (msg == WM_NCCALCSIZE && wParam != IntPtr.Zero)
            {
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == WM_SIZING)
            {
                var rc = (RECT)Marshal.PtrToStructure(lParam, typeof(RECT));
                double aspect = 390.0 / 680.0;
                int w = rc.Right - rc.Left;
                int h = rc.Bottom - rc.Top;
                int edge = wParam.ToInt32();
                if (edge == 3 || edge == 6) // Top or Bottom drag -> adjust width
                    rc.Right = rc.Left + (int)Math.Round(h * aspect);
                else // Side or Corner drag -> adjust height
                    rc.Bottom = rc.Top + (int)Math.Round(w / aspect);
                Marshal.StructureToPtr(rc, lParam, false);
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void BuildUI()
        {
            bool highContrast = SystemParameters.HighContrast;
            System.Windows.Media.Brush rimBrush = highContrast
                ? (System.Windows.Media.Brush)System.Windows.SystemColors.WindowTextBrush
                : new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(MediaColor.FromArgb(140, 255, 255, 255), 0.0),
                        new GradientStop(MediaColor.FromArgb(35, 255, 255, 255), 0.5),
                        new GradientStop(MediaColor.FromArgb(75, 255, 255, 255), 1.0)
                    },
                    new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));

            var root = new Border
            {
                Padding = new Thickness(16),
                Background = highContrast ? System.Windows.SystemColors.WindowBrush : new SolidColorBrush(MediaColor.FromArgb(145, 16, 20, 32)),
                BorderBrush = rimBrush,
                BorderThickness = new Thickness(1)
            };
            root.MouseLeftButtonDown += delegate(object s, System.Windows.Input.MouseButtonEventArgs e)
            {
                if (e.OriginalSource == root) { try { DragMove(); } catch { } }
            };

            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = "Pick Color", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = highContrast ? System.Windows.SystemColors.WindowTextBrush : System.Windows.Media.Brushes.White, Margin = new Thickness(0, 0, 0, 10) });

            // 2D Saturation / Value Pad
            var svGrid = new Grid { Height = 165, Margin = new Thickness(0, 0, 0, 10), ClipToBounds = true };
            _svPad = new Border { CornerRadius = new CornerRadius(12), Cursor = System.Windows.Input.Cursors.Cross };
            var svOverlay = new Border { CornerRadius = new CornerRadius(12), IsHitTestVisible = false };
            svOverlay.Background = new LinearGradientBrush(Colors.White, MediaColor.FromArgb(0, 255, 255, 255), 0);
            var svDark = new Border { CornerRadius = new CornerRadius(12), IsHitTestVisible = false };
            svDark.Background = new LinearGradientBrush(MediaColor.FromArgb(0, 0, 0, 0), Colors.Black, 90);
            var svCanvas = new Canvas { IsHitTestVisible = false };
            _svThumb = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), BorderBrush = System.Windows.Media.Brushes.White, BorderThickness = new Thickness(2), Background = System.Windows.Media.Brushes.Transparent };
            svCanvas.Children.Add(_svThumb);
            svGrid.Children.Add(_svPad); svGrid.Children.Add(svOverlay); svGrid.Children.Add(svDark); svGrid.Children.Add(svCanvas);
            _svPad.MouseLeftButtonDown += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) { _dragSv = true; _svPad.CaptureMouse(); SetSv(e.GetPosition(_svPad)); };
            _svPad.MouseMove += delegate(object s, System.Windows.Input.MouseEventArgs e) { if (_dragSv) SetSv(e.GetPosition(_svPad)); };
            _svPad.MouseLeftButtonUp += delegate { _dragSv = false; _svPad.ReleaseMouseCapture(); };
            stack.Children.Add(svGrid);

            // Rainbow Hue Bar
            var hueGrid = new Grid { Height = 18, Margin = new Thickness(0, 0, 0, 12) };
            var hueGrad = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0.5), EndPoint = new System.Windows.Point(1, 0.5) };
            hueGrad.GradientStops.Add(new GradientStop(MediaColor.FromRgb(255, 0, 0), 0.0));
            hueGrad.GradientStops.Add(new GradientStop(MediaColor.FromRgb(255, 255, 0), 0.167));
            hueGrad.GradientStops.Add(new GradientStop(MediaColor.FromRgb(0, 255, 0), 0.333));
            hueGrad.GradientStops.Add(new GradientStop(MediaColor.FromRgb(0, 255, 255), 0.5));
            hueGrad.GradientStops.Add(new GradientStop(MediaColor.FromRgb(0, 0, 255), 0.667));
            hueGrad.GradientStops.Add(new GradientStop(MediaColor.FromRgb(255, 0, 255), 0.833));
            hueGrad.GradientStops.Add(new GradientStop(MediaColor.FromRgb(255, 0, 0), 1.0));
            _hueBar = new Border { CornerRadius = new CornerRadius(9), Background = hueGrad, Cursor = System.Windows.Input.Cursors.Hand };
            var hueCanvas = new Canvas { IsHitTestVisible = false };
            _hueThumb = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), BorderBrush = System.Windows.Media.Brushes.White, BorderThickness = new Thickness(2), Background = System.Windows.Media.Brushes.Transparent };
            hueCanvas.Children.Add(_hueThumb);
            hueGrid.Children.Add(_hueBar); hueGrid.Children.Add(hueCanvas);
            _hueBar.MouseLeftButtonDown += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) { _dragHue = true; _hueBar.CaptureMouse(); SetHue(e.GetPosition(_hueBar)); };
            _hueBar.MouseMove += delegate(object s, System.Windows.Input.MouseEventArgs e) { if (_dragHue) SetHue(e.GetPosition(_hueBar)); };
            _hueBar.MouseLeftButtonUp += delegate { _dragHue = false; _hueBar.ReleaseMouseCapture(); };
            stack.Children.Add(hueGrid);

            // Preview Swatch + Hex Input
            var hexRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            hexRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            hexRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            hexRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _swatchPreview = new Border { Height = 32, CornerRadius = new CornerRadius(10), BorderBrush = new SolidColorBrush(MediaColor.FromArgb(100, 255, 255, 255)), BorderThickness = new Thickness(1) };
            _hexBox = new System.Windows.Controls.TextBox
            {
                Height = 32, Padding = new Thickness(10, 5, 10, 0), FontSize = 13,
                Background = new SolidColorBrush(MediaColor.FromArgb(40, 255, 255, 255)),
                Foreground = System.Windows.Media.Brushes.White,
                BorderBrush = new SolidColorBrush(MediaColor.FromArgb(55, 255, 255, 255)),
                BorderThickness = new Thickness(1), CaretBrush = System.Windows.Media.Brushes.White
            };
            _hexBox.TextChanged += OnHexChanged;
            Grid.SetColumn(_swatchPreview, 0); Grid.SetColumn(_hexBox, 2);
            hexRow.Children.Add(_swatchPreview); hexRow.Children.Add(_hexBox);
            stack.Children.Add(hexRow);

            // Quick Preset Dots
            var presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
            var presetCols = new[] {
                DrawColor.FromArgb(255, 55, 95), DrawColor.FromArgb(255, 155, 40), DrawColor.FromArgb(60, 235, 145),
                DrawColor.FromArgb(55, 200, 255), DrawColor.FromArgb(90, 130, 255), DrawColor.FromArgb(175, 85, 255),
                DrawColor.FromArgb(255, 90, 210), DrawColor.FromArgb(255, 255, 255)
            };
            foreach (var pc in presetCols)
            {
                var c = pc;
                var dot = new Border
                {
                    Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 8, 0),
                    Background = MainWindow.MakeGlassCapsuleBrush(c.R, c.G, c.B, 105),
                    BorderBrush = new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new GradientStop(MediaColor.FromArgb(165, 255, 255, 255), 0.0),
                            new GradientStop(MediaColor.FromArgb(45, 255, 255, 255), 0.55),
                            new GradientStop(MediaColor.FromArgb(90, 255, 255, 255), 1.0)
                        },
                        new System.Windows.Point(0, 0), new System.Windows.Point(1, 1)),
                    BorderThickness = new Thickness(1),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                dot.MouseLeftButtonDown += delegate { RgbToHsv(c, out _hue, out _sat, out _val); UpdateFromHsv(); };
                presets.Children.Add(dot);
            }
            stack.Children.Add(presets);

            // Apply / Cancel Buttons
            var btnRow = new Grid();
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var btnCancel = MakePillBtn("Cancel", MediaColor.FromArgb(45, 255, 255, 255));
            var btnOk = MakePillBtn("Apply", MediaColor.FromArgb(215, 255, 255, 255), MediaColor.FromRgb(16, 20, 32));
            btnCancel.Click += delegate { Confirmed = false; Close(); };
            btnOk.Click += delegate { Confirmed = true; Close(); };
            Grid.SetColumn(btnCancel, 0); Grid.SetColumn(btnOk, 2);
            btnRow.Children.Add(btnCancel); btnRow.Children.Add(btnOk);
            stack.Children.Add(btnRow);

            root.Child = stack;
            Content = root;
            Loaded += delegate { UpdateFromHsv(); };
        }

        private static Button MakePillBtn(string text, MediaColor bg, MediaColor? fg = null)
        {
            var b = new Button
            {
                Content = text, Height = 34, Background = new SolidColorBrush(bg),
                Foreground = new SolidColorBrush(fg ?? Colors.White), FontWeight = FontWeights.SemiBold, Cursor = System.Windows.Input.Cursors.Hand
            };
            var tmpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(17));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            var rim = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(MediaColor.FromArgb(145, 255, 255, 255), 0.0),
                    new GradientStop(MediaColor.FromArgb(35, 255, 255, 255), 0.5),
                    new GradientStop(MediaColor.FromArgb(75, 255, 255, 255), 1.0)
                },
                new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
            rim.Freeze();
            bd.SetValue(Border.BorderBrushProperty, rim);
            var grid = new FrameworkElementFactory(typeof(Grid));
            var lens = new FrameworkElementFactory(typeof(Border));
            lens.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
            lens.SetValue(Border.MarginProperty, new Thickness(1));
            lens.SetValue(Border.BorderThicknessProperty, new Thickness(1.2));
            var innerRim = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(MediaColor.FromArgb(145, 255, 255, 255), 0.0),
                    new GradientStop(MediaColor.FromArgb(14, 255, 255, 255), 0.45),
                    new GradientStop(MediaColor.FromArgb(62, 255, 255, 255), 1.0)
                },
                new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
            innerRim.Freeze();
            var innerSheen = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(MediaColor.FromArgb(56, 255, 255, 255), 0.0),
                    new GradientStop(MediaColor.FromArgb(4, 255, 255, 255), 0.35),
                    new GradientStop(MediaColor.FromArgb(30, 255, 255, 255), 1.0)
                },
                new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
            innerSheen.Freeze();
            lens.SetValue(Border.BorderBrushProperty, innerRim);
            lens.SetValue(Border.BackgroundProperty, innerSheen);
            lens.SetValue(UIElement.IsHitTestVisibleProperty, false);
            grid.AppendChild(lens);
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            grid.AppendChild(cp);
            bd.AppendChild(grid);
            tmpl.VisualTree = bd;
            b.Template = tmpl;
            return b;
        }

        private void SetSv(System.Windows.Point pt)
        {
            double w = Math.Max(1, _svPad.ActualWidth), h = Math.Max(1, _svPad.ActualHeight);
            _sat = Math.Max(0, Math.Min(1, pt.X / w));
            _val = Math.Max(0, Math.Min(1, 1.0 - (pt.Y / h)));
            UpdateFromHsv();
        }

        private void SetHue(System.Windows.Point pt)
        {
            double w = Math.Max(1, _hueBar.ActualWidth);
            _hue = Math.Max(0, Math.Min(359.9, (pt.X / w) * 360.0));
            UpdateFromHsv();
        }

        private void OnHexChanged(object sender, TextChangedEventArgs e)
        {
            if (_updatingHex) return;
            try
            {
                string t = _hexBox.Text.Trim();
                if (!t.StartsWith("#")) t = "#" + t;
                if (t.Length == 7)
                {
                    DrawColor c = ColorTranslator.FromHtml(t);
                    RgbToHsv(c, out _hue, out _sat, out _val);
                    UpdateFromHsv(false);
                }
            }
            catch { }
        }

        private void UpdateFromHsv(bool updateText = true)
        {
            DrawColor pureHue = HsvToRgb(_hue, 1.0, 1.0);
            _svPad.Background = new SolidColorBrush(MediaColor.FromRgb(pureHue.R, pureHue.G, pureHue.B));
            SelectedColor = HsvToRgb(_hue, _sat, _val);
            _swatchPreview.Background = MainWindow.MakeGlassCapsuleBrush(SelectedColor.R, SelectedColor.G, SelectedColor.B, 110);

            double svW = _svPad.ActualWidth > 0 ? _svPad.ActualWidth : 276;
            double svH = _svPad.ActualHeight > 0 ? _svPad.ActualHeight : 165;
            Canvas.SetLeft(_svThumb, _sat * svW - 7);
            Canvas.SetTop(_svThumb, (1.0 - _val) * svH - 7);

            double hueW = _hueBar.ActualWidth > 0 ? _hueBar.ActualWidth : 276;
            Canvas.SetLeft(_hueThumb, (_hue / 360.0) * hueW - 7);
            Canvas.SetTop(_hueThumb, 2);

            if (updateText)
            {
                _updatingHex = true;
                _hexBox.Text = string.Format("#{0:X2}{1:X2}{2:X2}", SelectedColor.R, SelectedColor.G, SelectedColor.B);
                _updatingHex = false;
            }
        }

        private static void RgbToHsv(DrawColor c, out double h, out double s, out double v)
        {
            int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
            h = c.GetHue(); s = (max == 0) ? 0 : 1.0 - (1.0 * min / max); v = max / 255.0;
        }

        private static DrawColor HsvToRgb(double h, double s, double v)
        {
            int hi = Convert.ToInt32(Math.Floor(h / 60.0)) % 6;
            double f = h / 60.0 - Math.Floor(h / 60.0);
            v *= 255.0;
            int vI = Convert.ToInt32(v), p = Convert.ToInt32(v * (1 - s)), q = Convert.ToInt32(v * (1 - f * s)), t = Convert.ToInt32(v * (1 - (1 - f) * s));
            switch (hi)
            {
                case 0: return DrawColor.FromArgb(vI, t, p);
                case 1: return DrawColor.FromArgb(q, vI, p);
                case 2: return DrawColor.FromArgb(p, vI, t);
                case 3: return DrawColor.FromArgb(p, q, vI);
                case 4: return DrawColor.FromArgb(t, p, vI);
                default: return DrawColor.FromArgb(vI, p, q);
            }
        }
    }

    // =========================================================
    // On-Demand WPF Liquid Glass Window
    // =========================================================
    public class MainWindow : Window
    {
        private readonly RgbEngine _engine;
        private Border _rootShell, _ambientOrb;
        private System.Windows.Shapes.Ellipse _orbSmokeBase;
        private Canvas _currentsCanvas;
        private System.Windows.Controls.Image _orbLensImage;
        private ScrollViewer _playlistScroll, _colorsScroll;
        private GradientStop _ambientStop, _liveRimTopStop, _liveRimStop, _liveBgTopStop, _liveBgStop, _liveTransportRimStop, _liveTransportBgStop, _livePanelRimTop, _livePanelRimBot, _liveInnerRimTop, _liveInnerRimBot, _liveSpecTop, _liveSpecBot;
        private DropShadowEffect _orbGlow;
        private SolidColorBrush _orbBrush;
        private SolidColorBrush _tabActiveBg, _tabClearBg, _tabMutedFg, _fgDark;
        private GradientStop _glowTextStop0, _glowTextStop1, _glowTextStop2, _sliderGradStop0, _sliderGradStop1, _sliderGradStop2;
        private System.Windows.Media.Brush _fgLight, _currentsTextBrush;
        private LinearGradientBrush _playlistLockRimBrush;
        private SolidColorBrush _rowActiveBg, _rowIdleBg, _rowActiveBorder, _rowIdleBorder, _rowSubFg;
        private LinearGradientBrush _tileBaseBrush, _tileActiveBaseBrush, _tileContourEdgeBrush, _tileInnerHaloBrush, _tileOuterRimBrush;
        private GradientStop _tileSpillMidStop, _tileSpillBotStop, _tileActiveMidStop, _tileActiveBotStop;
        private GradientStop _tileEdgeLeftStop, _tileEdgeRightStop;
        private GradientStop _tileHaloMidStop, _tileHaloBotStop;
        private GradientStop _tileRimMidStop, _tileRimBotStop;
        private System.Windows.Threading.DispatcherTimer _autoHideTimer;
        private int _lastUiActivityTick = Environment.TickCount;
        private int _lastUiR = -1, _lastUiG = -1, _lastUiB = -1, _lastUiAlpha = -1;
        private Geometry _orbHoleClip;
        private System.Windows.Point _dragStartPt;
        private int _dragSourcePos = -1, _dragSourceVis = -1, _dragHoverVis = -1, _justDroppedPos = -1;
        private bool _isDraggingPlaylist = false;
        private Border _dragRow = null;
        private double _dragSlotPitch = 60.0;
        private double _dragStartY = 0.0;
        private bool _lastBrightInvert = false;
        private DoubleAnimation _animHoverIn, _animHoverOut, _animPressIn, _animPressOut, _animThumbIn, _animThumbOut;
        private Grid _viewPlayer, _viewPlaylist, _viewColors, _viewSystem;
        private Border _playerEdgeGlow;
        private StackPanel _playlistItems;
        private TextBlock _playlistLockHint;
        private TextBlock _modelHeaderText, _metaText, _modeTitleText, _modeSubText, _speedVal, _maxBrightVal, _minBrightVal, _tempCoolVal, _tempHotVal, _idleDimMinVal, _idleMinVal, _autoHideMinVal, _statusToast;
        private Slider _speedSlider, _maxBrightSlider, _minBrightSlider, _tempCoolSlider, _tempHotSlider, _idleDimMinSlider, _idleMinSlider, _autoHideMinSlider;
        private Button _btnMin, _btnClose, _btnPrev, _btnPlayPause, _btnNext, _btnTestIcon, _btnPlaylist, _btnClosePlaylist, _btnLockMode, _btnTabPlayer, _btnTabBattery, _btnTabSystem, _btnOpenColors, _btnCloseColors;
        private Grid _viewBattery, _viewCurated;
        private StackPanel _curatedItems;
        private Button _btnCurated, _btnCloseCurated, _btnCuratedShuffle;
        private StackPanel _curatedBar;
        private CheckBox _chkCuratedShuffle;
        private Slider _curatedShuffleSlider;
        private TextBlock _curatedShuffleVal, _txtCuratedShuffle;
        private TextBlock _battSubHeader, _battPctText, _battStatusText, _battWattsText, _battVoltsText, _battHealthText, _battFwText, _battStopVal, _battStartVal, _battOffMinVal, _battDiagText;
        private CheckBox _chkBattLimit, _chkBattBypass, _chkBattRestoreExit;
        private Slider _battStopSlider, _battStartSlider, _battOffMinSlider;
        private Button _btnOffInhibit, _btnOffHold, _btnOffKeep, _btnOffAuto, _btnBattRefresh, _btnBattSetAuto, _btnBattSetInhibit, _btnBattSetHold, _btnBattResumeLoop;
        private bool _updatingBattUi = false;
        private Button _btnCyc1, _btnCyc2, _btnCyc3, _btnKeyCol, _btnPatternLockCol, _btnTempCool, _btnTempMid, _btnTempHot, _btnStartup;
        private CheckBox _chkCyc3, _chkKeyRandom, _chkKeyRgbCycle, _chkPatternColorLock, _chkBatterySaver, _chkIdleDim, _chkIdleSleep, _chkAutoHideUi;
        private System.Windows.Shapes.Path _iconPlay, _iconPause, _iconLock;

        private double _dispR = 38, _dispG = 40, _dispB = 46;
        private byte _lastActiveR = 38, _lastActiveG = 40, _lastActiveB = 46, _lastActiveOrbAlpha = 148;
        private bool _hasActiveColor = false;
        private readonly Stopwatch _renderClock = Stopwatch.StartNew();
        private Action _uiFrameAction;
        private long _lastRenderMs = 0;

        private const string WindowXaml = @"
<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        x:Name='RootShell' UseLayoutRounding='True' CornerRadius='8'>
    <Border.Background>
        <RadialGradientBrush Center='0.5,0.34' GradientOrigin='0.5,0.30' RadiusX='0.85' RadiusY='0.65'>
            <GradientStop x:Name='AmbientStop' Color='#55262830' Offset='0.0'/>
            <GradientStop Color='#78141824' Offset='0.58'/>
            <GradientStop Color='#900B0E17' Offset='1.0'/>
        </RadialGradientBrush>
    </Border.Background>
    <Border.Resources>
        <SolidColorBrush x:Key='LiveRimBrush' Color='#556E8BFF'/>
        <LinearGradientBrush x:Key='CurrentsGlowText' StartPoint='0,0' EndPoint='1,0.35'>
            <GradientStop Color='#FFFFB8D2' Offset='0.0'/>
            <GradientStop Color='#FFE6CEFF' Offset='0.48'/>
            <GradientStop Color='#FFFFFFFF' Offset='1.0'/>
        </LinearGradientBrush>
        <LinearGradientBrush x:Key='CurrentsSliderGrad' StartPoint='0,0.5' EndPoint='1,0.5'>
            <GradientStop Color='#FFE85A8F' Offset='0.0'/>
            <GradientStop Color='#FFD8A8FF' Offset='0.52'/>
            <GradientStop Color='#FFFFFFFF' Offset='1.0'/>
        </LinearGradientBrush>
        <LinearGradientBrush x:Key='LiveBtnBorder' StartPoint='0,0' EndPoint='1,1'>
            <GradientStop x:Name='LiveRimTopStop' Color='#60484C58' Offset='0.0'/>
            <GradientStop Color='#26FFFFFF' Offset='0.45'/>
            <GradientStop x:Name='LiveRimStop' Color='#703A3E48' Offset='1.0'/>
        </LinearGradientBrush>
        <LinearGradientBrush x:Key='LiveBtnBg' StartPoint='0,0' EndPoint='1,1'>
            <GradientStop x:Name='LiveBgTopStop' Color='#2430343E' Offset='0.0'/>
            <GradientStop Color='#10FFFFFF' Offset='0.48'/>
            <GradientStop x:Name='LiveBgStop' Color='#45282C36' Offset='1.0'/>
        </LinearGradientBrush>
        <LinearGradientBrush x:Key='LiveInnerRimBrush' StartPoint='0,0' EndPoint='1,1'>
            <GradientStop x:Name='LiveInnerRimTop' Color='#55484C58' Offset='0.0'/>
            <GradientStop Color='#0CFFFFFF' Offset='0.48'/>
            <GradientStop x:Name='LiveInnerRimBot' Color='#55383C46' Offset='1.0'/>
        </LinearGradientBrush>
        <RadialGradientBrush x:Key='LiveInnerShineBrush' Center='0.35,0.28' GradientOrigin='0.35,0.28' RadiusX='0.75' RadiusY='0.75'>
            <GradientStop x:Name='LiveSpecTop' Color='#20404450' Offset='0.0'/>
            <GradientStop Color='#00FFFFFF' Offset='0.70'/>
            <GradientStop x:Name='LiveSpecBot' Color='#24282C36' Offset='1.0'/>
        </RadialGradientBrush>
        <LinearGradientBrush x:Key='LiveTransportBorder' StartPoint='0,0' EndPoint='1,1'>
            <GradientStop x:Name='LiveTransportRimStop' Color='#70484C58' Offset='0.0'/>
            <GradientStop Color='#30FFFFFF' Offset='0.45'/>
            <GradientStop Color='#48FFFFFF' Offset='1.0'/>
        </LinearGradientBrush>
        <LinearGradientBrush x:Key='LiveTransportBg' StartPoint='0,0' EndPoint='1,1'>
            <GradientStop Color='#28FFFFFF' Offset='0.0'/>
            <GradientStop Color='#14FFFFFF' Offset='0.45'/>
            <GradientStop x:Name='LiveTransportBgStop' Color='#55383C46' Offset='1.0'/>
        </LinearGradientBrush>
        <LinearGradientBrush x:Key='LivePanelBorder' StartPoint='0,0' EndPoint='1,1'>
            <GradientStop x:Name='LivePanelRimTop' Color='#66FFFFFF' Offset='0.0'/>
            <GradientStop Color='#16FFFFFF' Offset='0.5'/>
            <GradientStop x:Name='LivePanelRimBot' Color='#55FFFFFF' Offset='1.0'/>
        </LinearGradientBrush>
        <Style x:Key='ScrubberSlider' TargetType='Slider'>
            <Setter Property='IsSnapToTickEnabled' Value='True'/>
            <Setter Property='TickFrequency' Value='1'/>
            <Setter Property='VerticalAlignment' Value='Center'/>
            <Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='Slider'>
                        <Grid Height='20' Background='Transparent'>
                            <Border Height='3.5' CornerRadius='1.75' Background='#38FFFFFF' VerticalAlignment='Center'/>
                            <Track x:Name='PART_Track'>
                                <Track.DecreaseRepeatButton>
                                    <RepeatButton Command='Slider.DecreaseLarge' IsTabStop='False'>
                                        <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Height='3.5' CornerRadius='1.75' Background='{StaticResource CurrentsSliderGrad}' VerticalAlignment='Center'/></ControlTemplate></RepeatButton.Template>
                                    </RepeatButton>
                                </Track.DecreaseRepeatButton>
                                <Track.IncreaseRepeatButton>
                                    <RepeatButton Command='Slider.IncreaseLarge' IsTabStop='False'>
                                        <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>
                                    </RepeatButton>
                                </Track.IncreaseRepeatButton>
                                <Track.Thumb>
                                    <Thumb x:Name='PART_Thumb' Width='15' Height='15'>
                                        <Thumb.Template>
                                            <ControlTemplate TargetType='Thumb'>
                                                <Border x:Name='ThumbBd' CornerRadius='7.5' BorderThickness='1' Background='#D8FFFFFF'>
                                                    <Border.BorderBrush>
                                                        <LinearGradientBrush StartPoint='0,0' EndPoint='1,1'>
                                                            <GradientStop Color='#EEFFFFFF' Offset='0.0'/>
                                                            <GradientStop Color='#55FFFFFF' Offset='0.55'/>
                                                            <GradientStop Color='#88FFFFFF' Offset='1.0'/>
                                                        </LinearGradientBrush>
                                                    </Border.BorderBrush>
                                                    <Border CornerRadius='6.5' Margin='0.5' BorderThickness='1' IsHitTestVisible='False'>
                                                        <Border.BorderBrush>
                                                            <LinearGradientBrush StartPoint='0,0' EndPoint='0,1'>
                                                                <GradientStop Color='#AAFFFFFF' Offset='0.0'/>
                                                                <GradientStop Color='#10FFFFFF' Offset='0.5'/>
                                                                <GradientStop Color='#44FFFFFF' Offset='1.0'/>
                                                            </LinearGradientBrush>
                                                        </Border.BorderBrush>
                                                        <Border.Background>
                                                            <RadialGradientBrush Center='0.35,0.28' GradientOrigin='0.35,0.28' RadiusX='0.7' RadiusY='0.7'>
                                                                <GradientStop Color='#70FFFFFF' Offset='0.0'/>
                                                                <GradientStop Color='#00FFFFFF' Offset='1.0'/>
                                                            </RadialGradientBrush>
                                                        </Border.Background>
                                                    </Border>
                                                </Border>
                                                <ControlTemplate.Triggers>
                                                    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='ThumbBd' Property='Background' Value='#FFFFFFFF'/></Trigger>
                                                    <Trigger Property='IsDragging' Value='True'><Setter TargetName='ThumbBd' Property='Background' Value='#FFFFFFFF'/></Trigger>
                                                </ControlTemplate.Triggers>
                                            </ControlTemplate>
                                        </Thumb.Template>
                                    </Thumb>
                                </Track.Thumb>
                            </Track>
                        </Grid>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key='CircleIconBtn' TargetType='Button'>
            <Setter Property='Width' Value='34'/><Setter Property='Height' Value='34'/>
            <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
            <Setter Property='Foreground' Value='{StaticResource CurrentsGlowText}'/><Setter Property='FontSize' Value='13'/><Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='Button'>
                        <Border x:Name='Bd' CornerRadius='17' BorderBrush='{StaticResource LiveBtnBorder}' Background='{StaticResource LiveBtnBg}' BorderThickness='1'>
                            <Grid>
                                <Border CornerRadius='16' Margin='1' BorderThickness='1.1' BorderBrush='{StaticResource LiveInnerRimBrush}' Background='{StaticResource LiveInnerShineBrush}' IsHitTestVisible='False'/>
                                <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                            </Grid>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='BorderBrush' Value='#AAFFFFFF'/><Setter TargetName='Bd' Property='Opacity' Value='0.94'/></Trigger>
                            <Trigger Property='IsPressed' Value='True'><Setter TargetName='Bd' Property='Opacity' Value='0.72'/></Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key='TransportBtn' TargetType='Button'>
            <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
            <Setter Property='Foreground' Value='{StaticResource CurrentsGlowText}'/><Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='Button'>
                        <Border x:Name='Bd' Width='{TemplateBinding Height}' Height='{TemplateBinding Height}' CornerRadius='32' BorderBrush='{StaticResource LiveTransportBorder}' Background='{StaticResource LiveTransportBg}' BorderThickness='1'>
                            <Grid>
                                <Border CornerRadius='31' Margin='1' BorderThickness='1.2' BorderBrush='{StaticResource LiveInnerRimBrush}' Background='{StaticResource LiveInnerShineBrush}' IsHitTestVisible='False'/>
                                <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                            </Grid>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='BorderBrush' Value='#AAFFFFFF'/><Setter TargetName='Bd' Property='Opacity' Value='0.94'/></Trigger>
                            <Trigger Property='IsPressed' Value='True'><Setter TargetName='Bd' Property='Opacity' Value='0.68'/></Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key='DockTabBtn' TargetType='Button'>
            <Setter Property='Height' Value='32'/><Setter Property='MinWidth' Value='88'/><Setter Property='Margin' Value='5,0'/>
            <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
            <Setter Property='Foreground' Value='#AAFFFFFF'/><Setter Property='FontSize' Value='10.5'/><Setter Property='FontWeight' Value='SemiBold'/><Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='Button'>
                        <Border x:Name='Bd' CornerRadius='16' Background='{TemplateBinding Background}' BorderBrush='{StaticResource LiveBtnBorder}' BorderThickness='1'>
                            <Grid>
                                <Border CornerRadius='15' Margin='1' BorderThickness='1.1' BorderBrush='{StaticResource LiveInnerRimBrush}' Background='{StaticResource LiveInnerShineBrush}' IsHitTestVisible='False'/>
                                <ContentPresenter Margin='14,0' HorizontalAlignment='Center' VerticalAlignment='Center'/>
                            </Grid>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='BorderBrush' Value='#AAFFFFFF'/></Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key='CleanToggle' TargetType='CheckBox'>
            <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
            <Setter Property='Foreground' Value='#E6FFFFFF'/><Setter Property='FontSize' Value='12.5'/><Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='CheckBox'>
                        <Grid Background='Transparent' Margin='0,0,2,0'>
                            <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
                            <ContentPresenter Grid.Column='0' VerticalAlignment='Center' Margin='0,0,12,0'/>
                            <Border x:Name='Track' Grid.Column='1' Width='40' Height='22' CornerRadius='11' Background='#520E121B' BorderBrush='#52FFFFFF' BorderThickness='1' VerticalAlignment='Center'>
                                <Border x:Name='Knob' Width='16' Height='16' CornerRadius='8' Background='#A4FFFFFF' HorizontalAlignment='Left' Margin='2,0,0,0'>
                                    <Border CornerRadius='7' BorderThickness='1' IsHitTestVisible='False'>
                                        <Border.BorderBrush>
                                            <LinearGradientBrush StartPoint='0,0' EndPoint='1,1'>
                                                <GradientStop Color='#AAFFFFFF' Offset='0.0'/>
                                                <GradientStop Color='#20FFFFFF' Offset='0.5'/>
                                                <GradientStop Color='#50FFFFFF' Offset='1.0'/>
                                            </LinearGradientBrush>
                                        </Border.BorderBrush>
                                    </Border>
                                </Border>
                            </Border>
                        </Grid>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsChecked' Value='True'>
                                <Setter TargetName='Track' Property='Background' Value='{StaticResource LiveBtnBg}'/>
                                <Setter TargetName='Track' Property='BorderBrush' Value='#C8FFFFFF'/>
                                <Setter TargetName='Knob' Property='HorizontalAlignment' Value='Right'/>
                                <Setter TargetName='Knob' Property='Margin' Value='0,0,2,0'/>
                                <Setter TargetName='Knob' Property='Background' Value='#F4FFFFFF'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key='ColorPill' TargetType='Button'>
            <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
            <Setter Property='Height' Value='32'/><Setter Property='MinWidth' Value='92'/><Setter Property='Margin' Value='0,0,8,0'/>
            <Setter Property='FontSize' Value='11.5'/><Setter Property='FontWeight' Value='SemiBold'/><Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='Button'>
                        <Border CornerRadius='16' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1'>
                            <Grid>
                                <Border CornerRadius='15' Margin='1' BorderThickness='1.1' BorderBrush='{DynamicResource LiveInnerRimBrush}' Background='{DynamicResource LiveInnerShineBrush}' IsHitTestVisible='False'/>
                                <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' Margin='12,0'/>
                            </Grid>
                        </Border>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style TargetType='ToolTip'>
            <Setter Property='OverridesDefaultStyle' Value='True'/>
            <Setter Property='HasDropShadow' Value='False'/>
            <Setter Property='Placement' Value='Bottom'/>
            <Setter Property='VerticalOffset' Value='6'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='ToolTip'>
                        <Border CornerRadius='10' Padding='9,5' Background='#E0101420' BorderBrush='{DynamicResource TileOuterRimBrush}' BorderThickness='1'>
                            <ContentPresenter>
                                <ContentPresenter.Resources>
                                    <Style TargetType='TextBlock'>
                                        <Setter Property='Foreground' Value='#EEFFFFFF'/>
                                        <Setter Property='FontSize' Value='10.5'/>
                                        <Setter Property='FontWeight' Value='SemiBold'/>
                                    </Style>
                                </ContentPresenter.Resources>
                            </ContentPresenter>
                        </Border>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key='SoftPanel' TargetType='Border'>
            <Setter Property='CornerRadius' Value='16'/><Setter Property='Padding' Value='14,12,16,12'/><Setter Property='Margin' Value='0,0,0,10'/>
            <Setter Property='BorderThickness' Value='1'/>
            <Setter Property='Background' Value='{DynamicResource TileBaseBrush}'/>
            <Setter Property='BorderBrush' Value='{DynamicResource TileOuterRimBrush}'/>
        </Style>
    </Border.Resources>
    <Viewbox Stretch='Uniform'>
    <Grid Width='390' Height='680'>
        <Grid.RowDefinitions><RowDefinition Height='44'/><RowDefinition Height='*'/><RowDefinition Height='66'/></Grid.RowDefinitions>
        <!-- Currents-Style Fluid Streamlines Flowing Around the Orb -->
        <Canvas x:Name='CurrentsCanvas' Grid.RowSpan='3' Panel.ZIndex='0' IsHitTestVisible='False' ClipToBounds='True' Opacity='0.48'/>
        <!-- Whole-Player Contour Glow Rim Frame (flush with Win11 DWMWCP_ROUND; RGB Studio gets soft colored edge spill) -->
        <Border Grid.RowSpan='3' Panel.ZIndex='8' CornerRadius='8' BorderThickness='1' BorderBrush='{DynamicResource LivePanelBorder}' Opacity='0.50' IsHitTestVisible='False'>
            <Grid>
                <Border CornerRadius='7' Margin='0.5' BorderThickness='1.8' BorderBrush='{DynamicResource TileContourEdgeBrush}' Opacity='0.46' IsHitTestVisible='False'/>
                <Border x:Name='PlayerEdgeGlow' CornerRadius='7' Margin='0.5' BorderThickness='2.4' BorderBrush='{DynamicResource TileInnerHaloBrush}' Background='{DynamicResource TileContourEdgeBrush}' Opacity='0.64' Visibility='Visible' IsHitTestVisible='False'>
                    <Border.OpacityMask>
                        <RadialGradientBrush Center='0.5,0.5' GradientOrigin='0.5,0.5' RadiusX='0.52' RadiusY='0.52'>
                            <GradientStop Color='#00000000' Offset='0.60'/>
                            <GradientStop Color='#78000000' Offset='0.86'/>
                            <GradientStop Color='#FF000000' Offset='1.0'/>
                        </RadialGradientBrush>
                    </Border.OpacityMask>
                </Border>
            </Grid>
        </Border>
        <!-- Apple Music Style Top & Bottom Edge Fade Scrims -->
        <Border Grid.Row='0' Panel.ZIndex='1' CornerRadius='8,8,0,0' VerticalAlignment='Stretch' IsHitTestVisible='False'>
            <Border.Background>
                <LinearGradientBrush StartPoint='0,0' EndPoint='0,1'>
                    <GradientStop Color='#5A0A0D16' Offset='0.0'/>
                    <GradientStop Color='#240D101B' Offset='0.72'/>
                    <GradientStop Color='#000D101B' Offset='1.0'/>
                </LinearGradientBrush>
            </Border.Background>
        </Border>
        <Border Grid.Row='1' Grid.RowSpan='2' Panel.ZIndex='1' CornerRadius='0,0,8,8' VerticalAlignment='Bottom' Height='68' IsHitTestVisible='False'>
            <Border.Background>
                <LinearGradientBrush StartPoint='0,1' EndPoint='0,0'>
                    <GradientStop Color='#720A0D16' Offset='0.0'/>
                    <GradientStop Color='#340D101B' Offset='0.58'/>
                    <GradientStop Color='#000D101B' Offset='1.0'/>
                </LinearGradientBrush>
            </Border.Background>
        </Border>
        <Grid Grid.Row='0' Panel.ZIndex='2' Margin='18,6,18,0'>
            <Button x:Name='BtnTestIcon' Width='28' Height='28' HorizontalAlignment='Left' VerticalAlignment='Center' ToolTip='Test HP WMI Connection' Style='{StaticResource CircleIconBtn}'>
                <Path Data='M 7 1 L 1 9 L 6 9 L 5 15 L 11 7 L 6 7 Z' Fill='{StaticResource CurrentsGlowText}' Width='10' Height='13' Stretch='Uniform'/>
            </Button>
            <Border Width='36' Height='4' CornerRadius='2' Background='#40FFFFFF' HorizontalAlignment='Center' VerticalAlignment='Top' Margin='0,10,0,0'/>
            <TextBlock x:Name='ModelHeaderText' Text='HP Victus' FontSize='11.5' FontWeight='SemiBold' Foreground='#AAFFFFFF' VerticalAlignment='Bottom' HorizontalAlignment='Center' Margin='0,0,0,4'/>
            <StackPanel Orientation='Horizontal' HorizontalAlignment='Right' VerticalAlignment='Center'>
                <Button x:Name='BtnMin' Content='—' Width='28' Height='28' FontSize='11' Margin='0,0,6,0' Style='{StaticResource CircleIconBtn}'/>
                <Button x:Name='BtnClose' Content='✕' Width='28' Height='28' FontSize='11' Style='{StaticResource CircleIconBtn}'/>
            </StackPanel>
        </Grid>
        <Grid x:Name='ViewPlayer' Panel.ZIndex='2' Grid.Row='1' Margin='26,8,26,0'>
            <Grid.RowDefinitions><RowDefinition Height='*'/><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
            <Grid Grid.Row='0' Panel.ZIndex='5' VerticalAlignment='Center' HorizontalAlignment='Center'>
                <!-- Masked Glass Base + Lens-Warped Currents Refraction Lines -->
                <Ellipse x:Name='OrbSmokeBase' Width='148' Height='148' Fill='#22181E2E' IsHitTestVisible='False'/>
                <Image x:Name='OrbLensImage' Width='148' Height='148' IsHitTestVisible='False' Opacity='0.75'>
                    <Image.Clip><EllipseGeometry Center='74,74' RadiusX='73.5' RadiusY='73.5'/></Image.Clip>
                </Image>
                <Border x:Name='AmbientOrb' Width='148' Height='148' CornerRadius='74' Background='#B8262830' BorderThickness='0.9'>
                    <Border.BorderBrush>
                        <LinearGradientBrush StartPoint='0.14,0.08' EndPoint='0.86,0.92'>
                            <GradientStop Color='#88FFFFFF' Offset='0.0'/>
                            <GradientStop Color='#12FFFFFF' Offset='0.35'/>
                            <GradientStop Color='#04FFFFFF' Offset='0.62'/>
                            <GradientStop Color='#42FFFFFF' Offset='1.0'/>
                        </LinearGradientBrush>
                    </Border.BorderBrush>
                    <Border.Effect><DropShadowEffect x:Name='OrbGlow' Color='#262830' BlurRadius='58' ShadowDepth='0' Opacity='0.86'/></Border.Effect>
                </Border>
                <Ellipse Width='148' Height='148' IsHitTestVisible='False'>
                    <Ellipse.Fill>
                        <RadialGradientBrush Center='0.33,0.25' GradientOrigin='0.33,0.25' RadiusX='0.70' RadiusY='0.70'>
                            <GradientStop Color='#5CFFFFFF' Offset='0.0'/><GradientStop Color='#00FFFFFF' Offset='0.58'/><GradientStop Color='#22000000' Offset='1.0'/>
                        </RadialGradientBrush>
                    </Ellipse.Fill>
                </Ellipse>
            </Grid>
            <TextBlock x:Name='MetaText' Grid.Row='1' Text='WMI · 1-Zone RGB · Idle' FontSize='11' Foreground='#99FFFFFF' HorizontalAlignment='Center' Margin='0,4,0,18'/>
            <StackPanel Grid.Row='2' Margin='0,0,0,14'>
                <TextBlock x:Name='ModeTitleText' Text='Random Color Pulse' FontSize='19' FontWeight='Bold' Foreground='{StaticResource CurrentsGlowText}' TextTrimming='CharacterEllipsis'/>
                <TextBlock x:Name='ModeSubText' Text='Breathe &amp; switch vibrant colors' FontSize='13' Foreground='#A8FFFFFF' Margin='0,2,0,0' TextTrimming='CharacterEllipsis'/>
            </StackPanel>
            <StackPanel Grid.Row='3' Margin='0,0,0,12'>
                <Slider x:Name='SpeedSlider' Minimum='1' Maximum='20' Value='8' Style='{StaticResource ScrubberSlider}'/>
                <Grid Margin='0,0,0,10'><TextBlock Text='Pulse Speed' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='SpeedVal' Text='8' FontSize='11' Foreground='#AAFFFFFF' HorizontalAlignment='Right'/></Grid>
                <Grid>
                    <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='16'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions>
                    <StackPanel Grid.Column='0'>
                        <Slider x:Name='MaxBrightSlider' Minimum='20' Maximum='100' Value='100' Style='{StaticResource ScrubberSlider}'/>
                        <Grid><TextBlock Text='Max Bright' FontSize='10.5' Foreground='#88FFFFFF'/><TextBlock x:Name='MaxBrightVal' Text='100%' FontSize='10.5' Foreground='#AAFFFFFF' HorizontalAlignment='Right'/></Grid>
                    </StackPanel>
                    <StackPanel Grid.Column='2'>
                        <Slider x:Name='MinBrightSlider' Minimum='0' Maximum='40' Value='5' Style='{StaticResource ScrubberSlider}'/>
                        <Grid><TextBlock Text='Min Floor' FontSize='10.5' Foreground='#88FFFFFF'/><TextBlock x:Name='MinBrightVal' Text='5%' FontSize='10.5' Foreground='#AAFFFFFF' HorizontalAlignment='Right'/></Grid>
                    </StackPanel>
                </Grid>
            </StackPanel>
            <Grid Grid.Row='4' Margin='12,4,12,8'>
                <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='*'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions>
                <Button x:Name='BtnPrev' Grid.Column='0' Height='50' Style='{StaticResource TransportBtn}'><Path Data='M 14 2 L 4 9 L 14 16 Z M 24 2 L 14 9 L 24 16 Z' Fill='{StaticResource CurrentsGlowText}' Width='26' Height='18' Stretch='Uniform'/></Button>
                <Button x:Name='BtnPlayPause' Grid.Column='1' Height='62' Style='{StaticResource TransportBtn}'>
                    <Grid>
                        <Path x:Name='IconPlay' Data='M 4 2 L 22 13 L 4 24 Z' Fill='{StaticResource CurrentsGlowText}' Width='24' Height='26' Stretch='Uniform' Visibility='Visible'/>
                        <Path x:Name='IconPause' Data='M 3 2 L 9 2 L 9 22 L 3 22 Z M 15 2 L 21 2 L 21 22 L 15 22 Z' Fill='{StaticResource CurrentsGlowText}' Width='22' Height='24' Stretch='Uniform' Visibility='Collapsed'/>
                    </Grid>
                </Button>
                <Button x:Name='BtnNext' Grid.Column='2' Height='50' Style='{StaticResource TransportBtn}'><Path Data='M 2 2 L 12 9 L 2 16 Z M 12 2 L 22 9 L 12 16 Z' Fill='{StaticResource CurrentsGlowText}' Width='26' Height='18' Stretch='Uniform'/></Button>
            </Grid>
            <Grid Grid.Row='5' Margin='0,2,0,2'>
                <Button x:Name='BtnLockMode' Width='30' Height='30' HorizontalAlignment='Left' ToolTip='Lock this preset as default on startup' Style='{StaticResource CircleIconBtn}'>
                    <Path x:Name='IconLock' Data='M 4 7 V 5 A 4 4 0 0 1 12 5 V 7 H 13 A 1 1 0 0 1 14 8 V 14 A 1 1 0 0 1 13 15 H 3 A 1 1 0 0 1 2 14 V 8 A 1 1 0 0 1 3 7 Z M 6 7 H 10 V 5 A 2 2 0 0 0 6 5 Z' Fill='#88FFFFFF' Width='12' Height='14' Stretch='Uniform'/>
                </Button>
                <StackPanel x:Name='CuratedBar' Orientation='Horizontal' HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='Collapsed'>
                    <Button x:Name='BtnCurated' Height='28' MinWidth='0' Padding='11,0' Margin='0,0,6,0' ToolTip='Curated Patterns' Style='{StaticResource ColorPill}' Background='#3AFFFFFF' Foreground='{StaticResource CurrentsGlowText}'>
                        <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
                            <Path Data='M 6 1 L 7.4 4.6 L 11 6 L 7.4 7.4 L 6 11 L 4.6 7.4 L 1 6 L 4.6 4.6 Z' Fill='{StaticResource CurrentsGlowText}' Width='10' Height='10' Stretch='Uniform' Margin='0,0,5,0'/>
                            <TextBlock Text='Curated' FontSize='10.5' FontWeight='SemiBold' Foreground='{StaticResource CurrentsGlowText}' VerticalAlignment='Center'/>
                        </StackPanel>
                    </Button>
                    <Button x:Name='BtnCuratedShuffle' Height='28' MinWidth='0' Padding='10,0' Margin='0' ToolTip='Shuffle Curated Patterns' Style='{StaticResource ColorPill}' Background='#2AFFFFFF' Foreground='#DDFFFFFF'>
                        <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
                            <Path Data='M 1 4 H 4 L 9 10 H 12 M 1 10 H 4 L 6 7.6 M 9 4 H 12 M 10 2 L 12 4 L 10 6 M 10 8 L 12 10 L 10 12' Stroke='#EEFFFFFF' StrokeThickness='1.35' Width='11' Height='11' Stretch='Uniform' Margin='0,0,4,0'/>
                            <TextBlock x:Name='TxtCuratedShuffle' Text='Shuffle' FontSize='10.5' FontWeight='SemiBold' Foreground='#EEFFFFFF' VerticalAlignment='Center'/>
                        </StackPanel>
                    </Button>
                </StackPanel>
                <StackPanel Orientation='Horizontal' HorizontalAlignment='Right'>
                    <Button x:Name='BtnOpenColors' Width='30' Height='30' Margin='0,0,8,0' ToolTip='Color Studio' Style='{StaticResource CircleIconBtn}'>
                        <Path Data='M 8 1 A 7 7 0 1 0 15 8 C 15 6.8 14 6 12.8 6 H 11 A 2 2 0 0 1 9 4 V 3.2 C 9 2 8.5 1 8 1 Z M 4.8 7 A 1.1 1.1 0 1 1 4.8 9.2 A 1.1 1.1 0 0 1 4.8 7 Z M 7.2 4.2 A 1.1 1.1 0 1 1 7.2 6.4 A 1.1 1.1 0 0 1 7.2 4.2 Z' Fill='{StaticResource CurrentsGlowText}' Width='13' Height='13' Stretch='Uniform'/>
                    </Button>
                    <Button x:Name='BtnPlaylist' Width='30' Height='30' ToolTip='Preset Playlist' Style='{StaticResource CircleIconBtn}'>
                    <Path Data='M 2 3 H 14 V 5 H 2 Z M 2 7.5 H 14 V 9.5 H 2 Z M 2 12 H 10 V 14 H 2 Z' Fill='{StaticResource CurrentsGlowText}' Width='12' Height='11' Stretch='Uniform'/>
                </Button>
                </StackPanel>
            </Grid>
        </Grid>
        <Grid x:Name='ViewPlaylist' Panel.ZIndex='2' Grid.Row='1' Margin='22,10,22,0' ClipToBounds='True' Visibility='Collapsed'>
            <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='*'/></Grid.RowDefinitions>
            <Grid Grid.Row='0' Margin='2,0,2,10'>
                <StackPanel>
                    <TextBlock Text='Preset Queue' FontSize='19' FontWeight='Bold' Foreground='{StaticResource CurrentsGlowText}'/>
                    <TextBlock x:Name='PlaylistLockHint' Text='Click to play · Drag to reorder · Tap lock to pin' FontSize='11.5' Foreground='#99FFFFFF' Margin='0,2,0,0'/>
                </StackPanel>
                <Button x:Name='BtnClosePlaylist' Content='Done' Width='60' Height='28' MinWidth='0' FontSize='11.5' HorizontalAlignment='Right' VerticalAlignment='Center' Background='{DynamicResource TileBaseBrush}' Foreground='{StaticResource CurrentsGlowText}' Style='{StaticResource ColorPill}' Margin='0'/>
            </Grid>
            <ScrollViewer x:Name='PlaylistScroll' Grid.Row='1' Margin='-8,0,-8,0' VerticalScrollBarVisibility='Hidden'>
                <ScrollViewer.OpacityMask>
                    <LinearGradientBrush StartPoint='0,0' EndPoint='0,1'>
                        <GradientStop Color='#55000000' Offset='0.0'/>
                        <GradientStop Color='#FF000000' Offset='0.035'/>
                        <GradientStop Color='#FF000000' Offset='0.93'/>
                        <GradientStop Color='#00000000' Offset='1.0'/>
                    </LinearGradientBrush>
                </ScrollViewer.OpacityMask>
                <StackPanel x:Name='PlaylistItems' Margin='8,4,8,12'/>
            </ScrollViewer>
        </Grid>
        <Grid x:Name='ViewCurated' Panel.ZIndex='2' Grid.Row='1' Margin='22,10,22,0' ClipToBounds='True' Visibility='Collapsed'>
            <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='*'/></Grid.RowDefinitions>
            <Grid Grid.Row='0' Margin='2,0,2,10'>
                <StackPanel>
                    <TextBlock Text='Curated Patterns' FontSize='19' FontWeight='Bold' Foreground='{StaticResource CurrentsGlowText}'/>
                    <TextBlock Text='Gradient presets · Tap to play · Lock to pin' FontSize='11.5' Foreground='#99FFFFFF' Margin='0,2,0,0'/>
                </StackPanel>
                <Button x:Name='BtnCloseCurated' Content='Done' Width='60' Height='28' MinWidth='0' FontSize='11.5' HorizontalAlignment='Right' VerticalAlignment='Center' Background='{DynamicResource TileBaseBrush}' Foreground='{StaticResource CurrentsGlowText}' Style='{StaticResource ColorPill}' Margin='0'/>
            </Grid>
            <ScrollViewer Grid.Row='1' Margin='-8,0,-8,0' VerticalScrollBarVisibility='Hidden'>
                <ScrollViewer.OpacityMask>
                    <LinearGradientBrush StartPoint='0,0' EndPoint='0,1'>
                        <GradientStop Color='#55000000' Offset='0.0'/>
                        <GradientStop Color='#FF000000' Offset='0.035'/>
                        <GradientStop Color='#FF000000' Offset='0.93'/>
                        <GradientStop Color='#00000000' Offset='1.0'/>
                    </LinearGradientBrush>
                </ScrollViewer.OpacityMask>
                <StackPanel x:Name='CuratedItems' Margin='8,4,8,12'/>
            </ScrollViewer>
        </Grid>
        <Grid x:Name='ViewColors' Panel.ZIndex='2' Grid.Row='1' Margin='22,12,22,0' ClipToBounds='True' Visibility='Collapsed'>
            <ScrollViewer x:Name='ColorsScroll' VerticalScrollBarVisibility='Hidden'>
                <ScrollViewer.OpacityMask>
                    <LinearGradientBrush StartPoint='0,0' EndPoint='0,1'>
                        <GradientStop Color='#55000000' Offset='0.0'/>
                        <GradientStop Color='#FF000000' Offset='0.035'/>
                        <GradientStop Color='#FF000000' Offset='0.93'/>
                        <GradientStop Color='#00000000' Offset='1.0'/>
                    </LinearGradientBrush>
                </ScrollViewer.OpacityMask>
                <StackPanel Margin='0,2,0,10'>
                    <Grid Margin='2,0,2,12'><TextBlock Text='Color Studio' FontSize='19' FontWeight='Bold' Foreground='{StaticResource CurrentsGlowText}' VerticalAlignment='Center'/><Button x:Name='BtnCloseColors' Content='Done' Width='60' Height='28' MinWidth='0' FontSize='11.5' HorizontalAlignment='Right' VerticalAlignment='Center' Background='{DynamicResource TileBaseBrush}' Foreground='{StaticResource CurrentsGlowText}' Style='{StaticResource ColorPill}' Margin='0'/></Grid>
                    <Border Style='{StaticResource SoftPanel}'>
                        <StackPanel>
                            <TextBlock Text='Custom Palette Cycle (2–3 Colors)' FontSize='12.5' FontWeight='SemiBold' Foreground='#DDFFFFFF' Margin='0,0,0,10'/>
                            <Grid Margin='0,0,0,10'><Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='8'/><ColumnDefinition Width='*'/><ColumnDefinition Width='8'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions><Button x:Name='BtnCyc1' Grid.Column='0' Content='Color 1' MinWidth='0' Margin='0' HorizontalAlignment='Stretch' Style='{StaticResource ColorPill}'/><Button x:Name='BtnCyc2' Grid.Column='2' Content='Color 2' MinWidth='0' Margin='0' HorizontalAlignment='Stretch' Style='{StaticResource ColorPill}'/><Button x:Name='BtnCyc3' Grid.Column='4' Content='Color 3' MinWidth='0' Margin='0' HorizontalAlignment='Stretch' Style='{StaticResource ColorPill}'/></Grid>
                            <CheckBox x:Name='ChkCyc3' Content='Include 3rd color in cycle' IsChecked='True' Style='{StaticResource CleanToggle}'/>
                        </StackPanel>
                    </Border>
                    <Border Style='{StaticResource SoftPanel}'>
                        <StackPanel>
                            <TextBlock Text='Keypress Flash' FontSize='12.5' FontWeight='SemiBold' Foreground='#DDFFFFFF' Margin='0,0,0,10'/>
                            <Grid><Grid.ColumnDefinitions><ColumnDefinition Width='Auto'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions><Button x:Name='BtnKeyCol' Content='Flash Color' Style='{StaticResource ColorPill}'/><CheckBox x:Name='ChkKeyRandom' Grid.Column='1' Content='Randomize per key' Style='{StaticResource CleanToggle}'/></Grid>
                            <CheckBox x:Name='ChkKeyRgbCycle' Margin='0,8,0,0' Style='{StaticResource CleanToggle}'><StackPanel Orientation='Horizontal' VerticalAlignment='Center'><TextBlock Text='Smooth ' VerticalAlignment='Center'/><Border CornerRadius='9' Padding='7,1.5' Margin='1,0,2,0' BorderThickness='1' VerticalAlignment='Center'><Border.BorderBrush><LinearGradientBrush StartPoint='0,0' EndPoint='1,0'><GradientStop Color='#88A78BFA' Offset='0.0'/><GradientStop Color='#8860A5FA' Offset='0.33'/><GradientStop Color='#8834D399' Offset='0.66'/><GradientStop Color='#88FB7185' Offset='1.0'/></LinearGradientBrush></Border.BorderBrush><Border.Background><LinearGradientBrush StartPoint='0,0' EndPoint='1,0'><GradientStop Color='#668B5CF6' Offset='0.0'/><GradientStop Color='#666366F1' Offset='0.17'/><GradientStop Color='#663B82F6' Offset='0.34'/><GradientStop Color='#6622C55E' Offset='0.50'/><GradientStop Color='#66EAB308' Offset='0.67'/><GradientStop Color='#66F97316' Offset='0.84'/><GradientStop Color='#66EF4444' Offset='1.0'/></LinearGradientBrush></Border.Background><TextBlock Text='Rainbow' FontSize='11' FontWeight='SemiBold' Foreground='#FFFFFFFF' VerticalAlignment='Center'/></Border><TextBlock Text=' RGB cycle' VerticalAlignment='Center'/></StackPanel></CheckBox>
                        </StackPanel>
                    </Border>
                    <Border Style='{StaticResource SoftPanel}'>
                        <StackPanel>
                            <TextBlock Text='Pattern Color Lock (Pulse / Heartbeat / Music)' FontSize='12.5' FontWeight='SemiBold' Foreground='#DDFFFFFF' Margin='0,0,0,10'/>
                            <Grid><Grid.ColumnDefinitions><ColumnDefinition Width='Auto'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions><Button x:Name='BtnPatternLockCol' Content='Lock Color' Style='{StaticResource ColorPill}'/><CheckBox x:Name='ChkPatternColorLock' Grid.Column='1' Content='Lock pattern color' Style='{StaticResource CleanToggle}'/></Grid>
                        </StackPanel>
                    </Border>
                    <Border Style='{StaticResource SoftPanel}'>
                        <StackPanel>
                            <TextBlock Text='Curated Patterns Shuffle' FontSize='12.5' FontWeight='SemiBold' Foreground='#DDFFFFFF' Margin='0,0,0,10'/>
                            <CheckBox x:Name='ChkCuratedShuffle' Content='Shuffle curated presets automatically' Margin='0,0,0,10' Style='{StaticResource CleanToggle}'/>
                            <Slider x:Name='CuratedShuffleSlider' Minimum='5' Maximum='300' Value='30' TickFrequency='5' IsSnapToTickEnabled='True' Style='{StaticResource ScrubberSlider}'/>
                            <Grid><TextBlock Text='Shuffle Interval' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='CuratedShuffleVal' Text='30s' FontSize='11' Foreground='#CCFFFFFF' HorizontalAlignment='Right'/></Grid>
                        </StackPanel>
                    </Border>
                    <Border Style='{StaticResource SoftPanel}'>
                        <StackPanel>
                            <TextBlock Text='Thermal Gauge Colors &amp; Range' FontSize='12.5' FontWeight='SemiBold' Foreground='#DDFFFFFF' Margin='0,0,0,10'/>
                            <Grid Margin='0,0,0,10'><Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='8'/><ColumnDefinition Width='*'/><ColumnDefinition Width='8'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions><Button x:Name='BtnTempCool' Grid.Column='0' Content='Cool' MinWidth='0' Margin='0' HorizontalAlignment='Stretch' Style='{StaticResource ColorPill}'/><Button x:Name='BtnTempMid' Grid.Column='2' Content='Warm' MinWidth='0' Margin='0' HorizontalAlignment='Stretch' Style='{StaticResource ColorPill}'/><Button x:Name='BtnTempHot' Grid.Column='4' Content='Hot' MinWidth='0' Margin='0' HorizontalAlignment='Stretch' Style='{StaticResource ColorPill}'/></Grid>
                            <Slider x:Name='TempCoolSlider' Minimum='30' Maximum='65' Value='45' Style='{StaticResource ScrubberSlider}'/>
                            <Grid Margin='0,0,0,6'><TextBlock Text='Cool Threshold' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='TempCoolVal' Text='45°C' FontSize='11' Foreground='#CCFFFFFF' HorizontalAlignment='Right'/></Grid>
                            <Slider x:Name='TempHotSlider' Minimum='65' Maximum='95' Value='80' Style='{StaticResource ScrubberSlider}'/>
                            <Grid><TextBlock Text='Hot Threshold' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='TempHotVal' Text='80°C' FontSize='11' Foreground='#CCFFFFFF' HorizontalAlignment='Right'/></Grid>
                        </StackPanel>
                    </Border>
                </StackPanel>
            </ScrollViewer>
        </Grid>
        <Grid x:Name='ViewBattery' Panel.ZIndex='2' Grid.Row='1' Margin='22,12,22,0' ClipToBounds='True' Visibility='Collapsed'>
            <ScrollViewer x:Name='BatteryScroll' VerticalScrollBarVisibility='Hidden' ClipToBounds='True' Margin='0,0,0,6'>
                <ScrollViewer.OpacityMask>
                    <LinearGradientBrush StartPoint='0,0' EndPoint='0,1'>
                        <GradientStop Color='#55000000' Offset='0.0'/>
                        <GradientStop Color='#FF000000' Offset='0.035'/>
                        <GradientStop Color='#FF000000' Offset='0.90'/>
                        <GradientStop Color='#00000000' Offset='1.0'/>
                    </LinearGradientBrush>
                </ScrollViewer.OpacityMask>
                <StackPanel Margin='0,2,0,24'>
                    <Grid Margin='2,0,2,12'>
                        <StackPanel>
                            <TextBlock Text='Battery Doctor' FontSize='19' FontWeight='Bold' Foreground='{StaticResource CurrentsGlowText}'/>
                            <TextBlock x:Name='BattSubHeader' Text='HP WMI 0x2B · Waiting for readout' FontSize='11' Foreground='#99FFFFFF' Margin='0,2,0,0'/>
                        </StackPanel>
                        <Button x:Name='BtnBattRefresh' Content='Sync' Width='58' Height='28' MinWidth='0' FontSize='11' HorizontalAlignment='Right' VerticalAlignment='Center' Background='{DynamicResource TileBaseBrush}' Foreground='{StaticResource CurrentsGlowText}' Style='{StaticResource ColorPill}' Margin='0'/>
                    </Grid>
                    <Border Style='{StaticResource SoftPanel}'>
                        <Grid>
                            <Grid.ColumnDefinitions><ColumnDefinition Width='Auto'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions>
                            <StackPanel Grid.Column='0' Margin='0,0,16,0' VerticalAlignment='Center'>
                                <TextBlock x:Name='BattPctText' Text='--%' FontSize='32' FontWeight='Bold' Foreground='{StaticResource CurrentsGlowText}'/>
                                <TextBlock x:Name='BattStatusText' Text='Initializing' FontSize='11.5' Foreground='#CCFFFFFF'/>
                            </StackPanel>
                            <StackPanel Grid.Column='1' VerticalAlignment='Center'>
                                <Grid Margin='0,0,0,4'><TextBlock Text='Power' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='BattWattsText' Text='0.0 W' FontSize='11' FontWeight='SemiBold' Foreground='#EEFFFFFF' HorizontalAlignment='Right'/></Grid>
                                <Grid Margin='0,0,0,4'><TextBlock Text='Voltage' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='BattVoltsText' Text='-- V' FontSize='11' FontWeight='SemiBold' Foreground='#EEFFFFFF' HorizontalAlignment='Right'/></Grid>
                                <Grid Margin='0,0,0,4'><TextBlock Text='Health' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='BattHealthText' Text='--%' FontSize='11' FontWeight='SemiBold' Foreground='#EEFFFFFF' HorizontalAlignment='Right'/></Grid>
                                <Grid><TextBlock Text='EC 0x2B' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='BattFwText' Text='--' FontSize='11' FontWeight='SemiBold' Foreground='#CCFFFFFF' HorizontalAlignment='Right'/></Grid>
                            </StackPanel>
                        </Grid>
                    </Border>
                    <Border Style='{StaticResource SoftPanel}'>
                        <StackPanel>
                            <CheckBox x:Name='ChkBattLimit' Content='Enable Charge Limiter' IsChecked='True' Margin='0,0,0,10' Style='{StaticResource CleanToggle}'/>
                            <CheckBox x:Name='ChkBattBypass' Content='Bypass to 100% (Travel Charge)' IsChecked='False' Margin='0,0,0,12' Style='{StaticResource CleanToggle}'/>
                            <Slider x:Name='BattStopSlider' Minimum='20' Maximum='100' Value='80' Style='{StaticResource ScrubberSlider}'/>
                            <Grid Margin='0,0,0,10'><TextBlock Text='Stop Charging At' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='BattStopVal' Text='80%' FontSize='11' Foreground='#CCFFFFFF' HorizontalAlignment='Right'/></Grid>
                            <Slider x:Name='BattStartSlider' Minimum='20' Maximum='100' Value='75' Style='{StaticResource ScrubberSlider}'/>
                            <Grid><TextBlock Text='Resume Charging At' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='BattStartVal' Text='75%' FontSize='11' Foreground='#CCFFFFFF' HorizontalAlignment='Right'/></Grid>
                        </StackPanel>
                    </Border>
                    <Border Style='{StaticResource SoftPanel}'>
                        <StackPanel>
                            <TextBlock Text='Shutdown / Standby Mode' FontSize='12.5' FontWeight='SemiBold' Foreground='#DDFFFFFF' Margin='0,0,0,4'/>
                            <TextBlock Text='Supported HP Victus models: Inhibit blocks charging cleanly; Hold may slow-charge (~2.3 W) on some boards.' FontSize='10' Foreground='#88FFFFFF' TextWrapping='Wrap' Margin='0,0,0,8'/>
                            <WrapPanel Margin='0,0,0,10'>
                                <Button x:Name='BtnOffInhibit' Content='Inhibit' MinWidth='66' Style='{StaticResource ColorPill}' Margin='0,0,6,6'/>
                                <Button x:Name='BtnOffHold' Content='Hold' MinWidth='58' Style='{StaticResource ColorPill}' Margin='0,0,6,6'/>
                                <Button x:Name='BtnOffKeep' Content='Keep' MinWidth='58' Style='{StaticResource ColorPill}' Margin='0,0,6,6'/>
                                <Button x:Name='BtnOffAuto' Content='Auto' MinWidth='58' Style='{StaticResource ColorPill}' Margin='0,0,0,6'/>
                            </WrapPanel>
                            <Slider x:Name='BattOffMinSlider' Minimum='15' Maximum='80' Value='40' Style='{StaticResource ScrubberSlider}'/>
                            <Grid Margin='0,0,0,10'><TextBlock Text='Allow Off-Charge Below' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='BattOffMinVal' Text='40%' FontSize='11' Foreground='#CCFFFFFF' HorizontalAlignment='Right'/></Grid>
                            <CheckBox x:Name='ChkBattRestoreExit' Content='Restore Auto charging on exit' IsChecked='True' Style='{StaticResource CleanToggle}'/>
                        </StackPanel>
                    </Border>
                    <Border Style='{StaticResource SoftPanel}'>
                        <StackPanel>
                            <TextBlock Text='Manual WMI Diagnostics (0x2B)' FontSize='12.5' FontWeight='SemiBold' Foreground='#DDFFFFFF' Margin='0,0,0,8'/>
                            <WrapPanel Margin='0,0,0,6'>
                                <Button x:Name='BtnBattSetAuto' Content='Set Auto' MinWidth='76' Style='{StaticResource ColorPill}' Margin='0,0,6,6'/>
                                <Button x:Name='BtnBattSetInhibit' Content='Set Inhibit' MinWidth='82' Style='{StaticResource ColorPill}' Margin='0,0,6,6'/>
                                <Button x:Name='BtnBattSetHold' Content='Set Hold' MinWidth='74' Style='{StaticResource ColorPill}' Margin='0,0,0,6'/>
                            </WrapPanel>
                            <Button x:Name='BtnBattResumeLoop' Content='Resume Auto Hysteresis Loop' Height='30' Background='#28FFFFFF' Foreground='#FFFFFFFF' Style='{StaticResource ColorPill}' MinWidth='180' Margin='0,2,0,8'/>
                            <TextBlock x:Name='BattDiagText' Text='Ready.' FontSize='10.5' Foreground='#99FFFFFF' TextWrapping='Wrap'/>
                        </StackPanel>
                    </Border>
                </StackPanel>
            </ScrollViewer>
        </Grid>
        <Grid x:Name='ViewSystem' Panel.ZIndex='2' Grid.Row='1' Margin='22,12,22,0' ClipToBounds='True' Visibility='Collapsed'>
            <ScrollViewer VerticalScrollBarVisibility='Hidden' ClipToBounds='True' Margin='0,0,0,6'>
                <ScrollViewer.OpacityMask>
                    <LinearGradientBrush StartPoint='0,0' EndPoint='0,1'>
                        <GradientStop Color='#55000000' Offset='0.0'/>
                        <GradientStop Color='#FF000000' Offset='0.035'/>
                        <GradientStop Color='#FF000000' Offset='0.90'/>
                        <GradientStop Color='#00000000' Offset='1.0'/>
                    </LinearGradientBrush>
                </ScrollViewer.OpacityMask>
            <StackPanel Margin='0,2,0,20'>
                <TextBlock Text='Power &amp; Startup' FontSize='19' FontWeight='Bold' Foreground='{StaticResource CurrentsGlowText}' Margin='2,0,0,12'/>
                <Border Style='{StaticResource SoftPanel}'>
                    <StackPanel>
                        <CheckBox x:Name='ChkBatterySaver' Content='Battery Saver (cap at 40% when ≤40% battery)' IsChecked='True' Margin='0,0,0,12' Style='{StaticResource CleanToggle}'/>
                        <CheckBox x:Name='ChkIdleDim' Content='Dim keyboard to 20% when idle' IsChecked='False' Margin='0,0,0,8' Style='{StaticResource CleanToggle}'/>
                        <Slider x:Name='IdleDimMinSlider' Minimum='1' Maximum='15' Value='1' Style='{StaticResource ScrubberSlider}'/>
                        <Grid Margin='0,0,0,12'><TextBlock Text='Idle Dim Delay' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='IdleDimMinVal' Text='1m' FontSize='11' Foreground='#CCFFFFFF' HorizontalAlignment='Right'/></Grid>
                        <CheckBox x:Name='ChkIdleSleep' Content='Turn off backlight when idle' IsChecked='False' Margin='0,0,0,8' Style='{StaticResource CleanToggle}'/>
                        <Slider x:Name='IdleMinSlider' Minimum='1' Maximum='30' Value='5' Style='{StaticResource ScrubberSlider}'/>
                        <Grid Margin='0,0,0,12'><TextBlock Text='Idle Sleep Delay' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='IdleMinVal' Text='5m' FontSize='11' Foreground='#CCFFFFFF' HorizontalAlignment='Right'/></Grid>
                        <CheckBox x:Name='ChkAutoHideUi' Content='Auto-close UI to tray when idle' IsChecked='False' Margin='0,0,0,8' Style='{StaticResource CleanToggle}'/>
                        <Slider x:Name='AutoHideMinSlider' Minimum='1' Maximum='15' Value='2' Style='{StaticResource ScrubberSlider}'/>
                        <Grid><TextBlock Text='UI Tray Timeout' FontSize='11' Foreground='#88FFFFFF'/><TextBlock x:Name='AutoHideMinVal' Text='2m' FontSize='11' Foreground='#CCFFFFFF' HorizontalAlignment='Right'/></Grid>
                    </StackPanel>
                </Border>
                <Border Style='{StaticResource SoftPanel}'>
                    <StackPanel>
                        <TextBlock Text='Windows Startup' FontSize='12.5' FontWeight='SemiBold' Foreground='#DDFFFFFF' Margin='0,0,0,10'/>
                        <Button x:Name='BtnStartup' Content='Enable Auto-Start at Boot' Height='36' Background='#30FFFFFF' Foreground='#FFFFFFFF' Style='{StaticResource ColorPill}' MinWidth='200' Margin='0'/>
                    </StackPanel>
                </Border>
                <TextBlock x:Name='StatusToast' Text='Closing this window frees all UI memory (~12 MB in tray).' FontSize='11.5' Foreground='#AAFFFFFF' TextWrapping='Wrap' Margin='4,4,4,0'/>
                <TextBlock x:Name='VersionLabel' Text='VictusUtilities' FontSize='10.5' Foreground='#D8FFFFFF' HorizontalAlignment='Right' Margin='4,8,4,14'/>
            </StackPanel>
            </ScrollViewer>
        </Grid>
        <Grid Grid.Row='2' Panel.ZIndex='2' VerticalAlignment='Center' HorizontalAlignment='Center'>
            <StackPanel Orientation='Horizontal'>
                <Button x:Name='BtnTabPlayer' Content='RGB STUDIO' FontSize='10.5' Padding='16,0' Background='#734C3E5C' Foreground='{StaticResource CurrentsGlowText}' Style='{StaticResource DockTabBtn}'/>
                <Button x:Name='BtnTabBattery' Content='BATTERY DOCTOR' FontSize='10.5' Padding='16,0' Background='#660A0D16' Style='{StaticResource DockTabBtn}'/>
                <Button x:Name='BtnTabSystem' Content='SYSTEM' FontSize='10.5' Padding='16,0' Background='#660A0D16' Style='{StaticResource DockTabBtn}'/>
            </StackPanel>
        </Grid>
        <Thumb x:Name='ResizeGrip' Grid.Row='2' Panel.ZIndex='10' Width='16' Height='16' HorizontalAlignment='Right' VerticalAlignment='Bottom' Margin='0,0,4,4' Opacity='0.35' Cursor='SizeNWSE'>
            <Thumb.Template>
                <ControlTemplate TargetType='Thumb'>
                    <Grid Background='Transparent'>
                        <Path Data='M 13,4 L 4,13 M 13,9 L 9,13' Stroke='#38FFFFFF' StrokeThickness='1.3' StrokeStartLineCap='Round' StrokeEndLineCap='Round'/>
                    </Grid>
                </ControlTemplate>
            </Thumb.Template>
        </Thumb>
    </Grid>
    </Viewbox>
</Border>";

        public MainWindow(RgbEngine engine)
        {
            _engine = engine;
            Title = "Victus Utilities " + RgbEngine.AppVersion;
            Width = 360;
            Height = 628;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = System.Windows.Media.Brushes.Transparent;
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI");

            try
            {
                using (var ico = RgbEngine.GetAppIcon(_engine.ExePath))
                    Icon = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            }
            catch { }

            MouseLeftButtonDown += delegate(object s, System.Windows.Input.MouseButtonEventArgs e)
            {
                if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed && !(e.OriginalSource is System.Windows.Controls.Primitives.Thumb))
                { try { DragMove(); } catch { } }
            };

            SourceInitialized += OnSourceInitialized;
            var root = (Border)XamlReader.Parse(WindowXaml);
            _rootShell = root;
            Content = root;
            WireControls(root);
            SyncFromEngine();
            RefreshStartupButton();
            SwitchTab(0);
            Loaded += delegate { AttachFluidMotionRecursive(this); };

            _engine.FrameUpdated += OnEngineFrame;
            CompositionTarget.Rendering += OnUiRenderFrame;
            PreviewMouseMove += delegate { _lastUiActivityTick = Environment.TickCount; };
            PreviewMouseDown += delegate { _lastUiActivityTick = Environment.TickCount; };
            PreviewKeyDown += delegate { _lastUiActivityTick = Environment.TickCount; };
            _autoHideTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _autoHideTimer.Tick += delegate
            {
                if (_engine.AutoHideUi && (uint)(Environment.TickCount - _lastUiActivityTick) >= (uint)(_engine.AutoHideMins * 60000))
                    Close();
            };
            _autoHideTimer.Start();
            Closing += delegate { _autoHideTimer.Stop(); _engine.FrameUpdated -= OnEngineFrame; CompositionTarget.Rendering -= OnUiRenderFrame; };
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            var src = HwndSource.FromHwnd(hwnd);
            if (src != null && src.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Colors.Transparent;

            int dark = 1; NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4);
            int round = NativeMethods.DWMWCP_ROUND; NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);
            int noColor = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
            NativeMethods.DwmSetWindowAttribute(hwnd, 34, ref noColor, 4); // DWMWA_BORDER_COLOR
            NativeMethods.DwmSetWindowAttribute(hwnd, 35, ref noColor, 4); // DWMWA_CAPTION_COLOR (kills orange top bar)

            // AccentState=3 (DWM BlurBehind) stays 100% frosted translucent even when unfocused & has zero drag lag
            var accent = new NativeMethods.ACCENT_POLICY
            {
                AccentState = 3,
                AccentFlags = 0,
                GradientColor = 0
            };
            int size = Marshal.SizeOf(accent);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new NativeMethods.WINDOWCOMPOSITIONATTRIBDATA { Attribute = 19, Data = ptr, SizeOfData = size };
            NativeMethods.SetWindowCompositionAttribute(hwnd, ref data);
            Marshal.FreeHGlobal(ptr);
        }

        private static PathGeometry PointsToSmoothBezier(System.Collections.Generic.List<System.Windows.Point> pts)
        {
            var fig = new PathFigure { StartPoint = pts[0], IsClosed = false };
            var bez = new PolyBezierSegment();
            for (int i = 0; i < pts.Count - 1; i++)
            {
                var p0 = pts[Math.Max(0, i - 1)];
                var p1 = pts[i];
                var p2 = pts[i + 1];
                var p3 = pts[Math.Min(pts.Count - 1, i + 2)];
                bez.Points.Add(new System.Windows.Point(p1.X + (p2.X - p0.X) / 6.0, p1.Y + (p2.Y - p0.Y) / 6.0));
                bez.Points.Add(new System.Windows.Point(p2.X - (p3.X - p1.X) / 6.0, p2.Y - (p3.Y - p1.Y) / 6.0));
                bez.Points.Add(p2);
            }
            fig.Segments.Add(bez);
            var g = new PathGeometry();
            g.Figures.Add(fig);
            return g;
        }

        private void BuildCurrentsStreamlines()
        {
            if (_currentsCanvas == null) return;
            _currentsCanvas.Children.Clear();

            // Orb center in window coordinates (390x680): x=195, y=168, radius=78
            double cx = 195.0, cy = 168.0, R = 74.0;
            double cosA = 0.70710678, sinA = 0.70710678;

            for (int lineIdx = -13; lineIdx <= 13; lineIdx++)
            {
                double b = lineIdx * 17.0;
                bool isCrimson = (lineIdx == 0);
                bool isAmber = (lineIdx == 1);

                var bgPts = new System.Collections.Generic.List<System.Windows.Point>(52);

                for (double s = -280; s <= 430; s += 14)
                {
                    // Smooth potential-flow deflection around cylinder (no sharp cusp)
                    double r2 = s * s + b * b + 1800.0;
                    double bFlow = b * (1.0 + (R * R * 1.15) / r2);

                    // Laminar on top-right (b < 0), gentle organic S-wave wake on bottom-left downstream (b >= 0, s > -10)
                    double wake = 0.0;
                    if (b >= -8.0 && s > -30.0)
                    {
                        double sFade = Math.Min(1.0, Math.Max(0.0, (s + 30.0) / 140.0));
                        sFade = sFade * sFade * (3.0 - 2.0 * sFade); // smoothstep
                        double bFade = Math.Exp(-Math.Max(0.0, b - 40.0) / 150.0);
                        wake = sFade * bFade * 11.0 * Math.Sin(s * 0.032 - lineIdx * 0.45);
                    }

                    double u = s;
                    double v = bFlow + wake;
                    double px = cx + u * cosA - v * sinA;
                    double py = cy + u * sinA + v * cosA;
                    bgPts.Add(new System.Windows.Point(px, py));


                }

                System.Windows.Media.Brush stroke;
                double thick = 1.0;
                if (isCrimson)
                {
                    var lg = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(1, 1) };
                    lg.GradientStops.Add(new GradientStop(MediaColor.FromArgb(165, 255, 55, 110), 0.0));
                    lg.GradientStops.Add(new GradientStop(MediaColor.FromArgb(175, 255, 80, 95), 0.55));
                    lg.GradientStops.Add(new GradientStop(MediaColor.FromArgb(160, 255, 175, 45), 1.0));
                    stroke = lg;
                    thick = 2.5;
                }
                else if (isAmber)
                {
                    stroke = new SolidColorBrush(MediaColor.FromArgb(65, 255, 165, 65));
                    thick = 1.25;
                }
                else
                {
                    byte a = (byte)(Math.Abs(lineIdx) % 2 == 0 ? 44 : 26);
                    stroke = new SolidColorBrush(MediaColor.FromArgb(a, 235, 240, 255));
                }

                var geom = PointsToSmoothBezier(bgPts);
                geom.Freeze();
                stroke.Freeze();
                _currentsCanvas.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = geom,
                    Stroke = stroke,
                    StrokeThickness = thick
                });
            }
        }

        private void RenderOpticalOrbLens()
        {
            if (_currentsCanvas == null || _orbLensImage == null || _ambientOrb == null) return;
            try
            {
                const int S = 148;
                const double R = 74.0;
                // Measure exact laid-out orb position relative to CurrentsCanvas so refracted lines meet the rim seamlessly
                System.Windows.Point orbTopLeft = _ambientOrb.TranslatePoint(new System.Windows.Point(0, 0), _currentsCanvas);

                _currentsCanvas.Clip = null;
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    var vb = new VisualBrush(_currentsCanvas)
                    {
                        ViewboxUnits = BrushMappingMode.Absolute,
                        Viewbox = new Rect(orbTopLeft.X, orbTopLeft.Y, S, S),
                        Stretch = Stretch.Fill
                    };
                    dc.DrawRectangle(vb, null, new Rect(0, 0, S, S));
                }
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(S, S, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);

                int stride = S * 4;
                byte[] src = new byte[S * stride];
                byte[] dst = new byte[S * stride];
                rtb.CopyPixels(src, stride, 0);

                const double nR = 1.49;    // Red channel IOR (bends least)
                const double nG = 1.515;   // Green baseline IOR (~1.51-1.52)
                const double nB = 1.54;    // Blue channel IOR (bends most)
                const double uvDisp = 0.0035; // UV displacement multiplier (0.002-0.005)
                const double f0 = 0.04;    // Schlick F0 at normal incidence (4%)

                for (int y = 0; y < S; y++)
                {
                    double ny = (y - R) / R;
                    for (int x = 0; x < S; x++)
                    {
                        double nx = (x - R) / R;
                        double r2 = nx * nx + ny * ny;
                        if (r2 >= 1.0) continue;

                        double r = Math.Sqrt(r2);
                        double nz = Math.Sqrt(1.0 - r2);
                        // SmoothStep bevel zone: flat center (IOR_eff ~ 1.0), ramps up smoothly toward rim
                        double t = Math.Max(0.0, Math.Min(1.0, (r - 0.18) / 0.82));
                        double smoothBevel = t * t * (3.0 - 2.0 * t);

                        double kR = 1.0, kG = 1.0, kB = 1.0;
                        if (r > 1e-4)
                        {
                            double thetaI = Math.Asin(Math.Min(0.9999, r));
                            double defR = Math.Sin(thetaI - Math.Asin(Math.Min(0.9999, r / nR)));
                            double defG = Math.Sin(thetaI - Math.Asin(Math.Min(0.9999, r / nG)));
                            double defB = Math.Sin(thetaI - Math.Asin(Math.Min(0.9999, r / nB)));

                            double baseFactor = 0.660 * smoothBevel; // eta = 1.0 / 1.515 ~ 0.660
                            double caSplit = uvDisp * smoothBevel * S;
                            kR = Math.Max(0.20, 1.0 - baseFactor * (defR / r) + (caSplit / R));
                            kG = Math.Max(0.20, 1.0 - baseFactor * (defG / r));
                            kB = Math.Max(0.20, 1.0 - baseFactor * (defB / r) - (caSplit / R));
                        }

                        double sxR = R + nx * kR * R, syR = R + ny * kR * R;
                        double sxG = R + nx * kG * R, syG = R + ny * kG * R;
                        double sxB = R + nx * kB * R, syB = R + ny * kB * R;

                        double rVal = SampleSoft(src, S, stride, sxR, syR, 2);
                        double gVal = SampleSoft(src, S, stride, sxG, syG, 1);
                        double bVal = SampleSoft(src, S, stride, sxB, syB, 0);
                        double aVal = SampleSoft(src, S, stride, sxG, syG, 3);

                        // +15% color saturation boost so refracted hues stay vibrant
                        double luma = 0.2126 * rVal + 0.7152 * gVal + 0.0722 * bVal;
                        rVal = Math.Max(0.0, luma + (rVal - luma) * 1.15);
                        gVal = Math.Max(0.0, luma + (gVal - luma) * 1.15);
                        bVal = Math.Max(0.0, luma + (bVal - luma) * 1.15);

                        // Schlick Fresnel rim lighting: F0 + (1 - F0) * (1 - cosTheta)^4
                        double fresnel = (f0 + (1.0 - f0) * Math.Pow(1.0 - nz, 4.0)) * 58.0;

                        // ~2% monochrome micro-noise to prevent banding and mimic scattering
                        int hash = ((x * 73856093) ^ (y * 19349663)) & 0xFF;
                        double grain = ((hash / 255.0) - 0.5) * 6.0;

                        int dstIdx = y * stride + x * 4;
                        dst[dstIdx + 0] = (byte)Math.Max(0, Math.Min(255, bVal + fresnel + grain));
                        dst[dstIdx + 1] = (byte)Math.Max(0, Math.Min(255, gVal + fresnel + grain));
                        dst[dstIdx + 2] = (byte)Math.Max(0, Math.Min(255, rVal + fresnel + grain));
                        dst[dstIdx + 3] = (byte)Math.Max(0, Math.Min(255, aVal + fresnel * 0.72));
                    }
                }

                var wb = new System.Windows.Media.Imaging.WriteableBitmap(S, S, 96, 96, PixelFormats.Pbgra32, null);
                wb.WritePixels(new Int32Rect(0, 0, S, S), dst, stride, 0);
                wb.Freeze();
                _orbLensImage.Source = wb;

                // Exclude the exact laid-out orb interior from CurrentsCanvas so un-refracted lines do not bleed through
                var orbHole = new CombinedGeometry(
                    GeometryCombineMode.Exclude,
                    new RectangleGeometry(new Rect(0, 0, 390, 680)),
                    new EllipseGeometry(new System.Windows.Point(orbTopLeft.X + R, orbTopLeft.Y + R), 73.5, 73.5));
                orbHole.Freeze();
                _orbHoleClip = orbHole;
                if (_viewPlayer != null && _viewPlayer.Visibility == Visibility.Visible)
                    _currentsCanvas.Clip = _orbHoleClip;
            }
            catch { }
        }

        private static double SampleSoft(byte[] buf, int size, int stride, double fx, double fy, int ch)
        {
            double c = SampleChannel(buf, size, stride, fx, fy, ch) * 0.44;
            double n = SampleChannel(buf, size, stride, fx, fy - 1.1, ch) * 0.14;
            double s = SampleChannel(buf, size, stride, fx, fy + 1.1, ch) * 0.14;
            double w = SampleChannel(buf, size, stride, fx - 1.1, fy, ch) * 0.14;
            double e = SampleChannel(buf, size, stride, fx + 1.1, fy, ch) * 0.14;
            return c + n + s + w + e;
        }

        private static double SampleChannel(byte[] buf, int size, int stride, double fx, double fy, int ch)
        {
            int x0 = Math.Max(0, Math.Min(size - 2, (int)fx));
            int y0 = Math.Max(0, Math.Min(size - 2, (int)fy));
            double tx = Math.Max(0.0, Math.Min(1.0, fx - x0));
            double ty = Math.Max(0.0, Math.Min(1.0, fy - y0));

            double c00 = buf[y0 * stride + x0 * 4 + ch];
            double c10 = buf[y0 * stride + (x0 + 1) * 4 + ch];
            double c01 = buf[(y0 + 1) * stride + x0 * 4 + ch];
            double c11 = buf[(y0 + 1) * stride + (x0 + 1) * 4 + ch];

            double top = c00 + (c10 - c00) * tx;
            double bot = c01 + (c11 - c01) * tx;
            return top + (bot - top) * ty;
        }

        private void WireControls(FrameworkElement root)
        {
            _ambientStop = (GradientStop)root.FindName("AmbientStop");
            _liveRimTopStop = (GradientStop)root.FindName("LiveRimTopStop");
            _liveRimStop = (GradientStop)root.FindName("LiveRimStop");
            _liveBgTopStop = (GradientStop)root.FindName("LiveBgTopStop");
            _liveBgStop = (GradientStop)root.FindName("LiveBgStop");
            _liveTransportRimStop = (GradientStop)root.FindName("LiveTransportRimStop");
            _liveTransportBgStop = (GradientStop)root.FindName("LiveTransportBgStop");
            _livePanelRimTop = (GradientStop)root.FindName("LivePanelRimTop");
            _livePanelRimBot = (GradientStop)root.FindName("LivePanelRimBot");
            _liveInnerRimTop = (GradientStop)root.FindName("LiveInnerRimTop");
            _liveInnerRimBot = (GradientStop)root.FindName("LiveInnerRimBot");
            _liveSpecTop = (GradientStop)root.FindName("LiveSpecTop");
            _liveSpecBot = (GradientStop)root.FindName("LiveSpecBot");
            _ambientOrb = (Border)root.FindName("AmbientOrb");
            _orbSmokeBase = (System.Windows.Shapes.Ellipse)root.FindName("OrbSmokeBase");
            _orbLensImage = (System.Windows.Controls.Image)root.FindName("OrbLensImage");
            _currentsCanvas = (Canvas)root.FindName("CurrentsCanvas");
            _playlistScroll = (ScrollViewer)root.FindName("PlaylistScroll");
            _colorsScroll = (ScrollViewer)root.FindName("ColorsScroll");

            if (!SystemParameters.HighContrast)
            {
                BuildCurrentsStreamlines();
                _currentsCanvas.CacheMode = new BitmapCache { EnableClearType = false, RenderAtScale = 1.0 };
                Loaded += delegate { RenderOpticalOrbLens(); };

            }

            _orbGlow = (DropShadowEffect)root.FindName("OrbGlow");
            _viewPlayer = (Grid)root.FindName("ViewPlayer");
            _playerEdgeGlow = root.FindName("PlayerEdgeGlow") as Border;
            _viewPlaylist = (Grid)root.FindName("ViewPlaylist");
            _playlistItems = (StackPanel)root.FindName("PlaylistItems");
            _playlistLockHint = (TextBlock)root.FindName("PlaylistLockHint");
            _viewColors = (Grid)root.FindName("ViewColors");
            _viewSystem = (Grid)root.FindName("ViewSystem");
            _modelHeaderText = (TextBlock)root.FindName("ModelHeaderText");
            if (_modelHeaderText != null && !string.IsNullOrEmpty(_engine.SystemModel)) _modelHeaderText.Text = _engine.SystemModel;
            _metaText = (TextBlock)root.FindName("MetaText");
            _modeTitleText = (TextBlock)root.FindName("ModeTitleText");
            _modeSubText = (TextBlock)root.FindName("ModeSubText");
            _speedSlider = (Slider)root.FindName("SpeedSlider");
            _speedVal = (TextBlock)root.FindName("SpeedVal");
            _maxBrightSlider = (Slider)root.FindName("MaxBrightSlider");
            _maxBrightVal = (TextBlock)root.FindName("MaxBrightVal");
            _minBrightSlider = (Slider)root.FindName("MinBrightSlider");
            _minBrightVal = (TextBlock)root.FindName("MinBrightVal");
            _btnMin = (Button)root.FindName("BtnMin");
            _btnClose = (Button)root.FindName("BtnClose");
            _btnPrev = (Button)root.FindName("BtnPrev");
            _btnPlayPause = (Button)root.FindName("BtnPlayPause");
            _btnNext = (Button)root.FindName("BtnNext");
            _btnTestIcon = (Button)root.FindName("BtnTestIcon");
            _btnPlaylist = (Button)root.FindName("BtnPlaylist");
            _btnClosePlaylist = (Button)root.FindName("BtnClosePlaylist");
            _btnLockMode = (Button)root.FindName("BtnLockMode");
            _iconLock = (System.Windows.Shapes.Path)root.FindName("IconLock");
            _iconPlay = (System.Windows.Shapes.Path)root.FindName("IconPlay");
            _iconPause = (System.Windows.Shapes.Path)root.FindName("IconPause");
            _btnTabPlayer = (Button)root.FindName("BtnTabPlayer");
            _btnTabSystem = (Button)root.FindName("BtnTabSystem");
            _btnCyc1 = (Button)root.FindName("BtnCyc1");
            _btnCyc2 = (Button)root.FindName("BtnCyc2");
            _btnCyc3 = (Button)root.FindName("BtnCyc3");
            _chkCyc3 = (CheckBox)root.FindName("ChkCyc3");
            _btnKeyCol = (Button)root.FindName("BtnKeyCol");
            _btnPatternLockCol = (Button)root.FindName("BtnPatternLockCol");
            _chkPatternColorLock = (CheckBox)root.FindName("ChkPatternColorLock");
            _chkKeyRandom = (CheckBox)root.FindName("ChkKeyRandom");
            _chkKeyRgbCycle = (CheckBox)root.FindName("ChkKeyRgbCycle");
            _btnTempCool = (Button)root.FindName("BtnTempCool");
            _btnTempMid = (Button)root.FindName("BtnTempMid");
            _btnTempHot = (Button)root.FindName("BtnTempHot");
            _tempCoolSlider = (Slider)root.FindName("TempCoolSlider");
            _tempCoolVal = (TextBlock)root.FindName("TempCoolVal");
            _tempHotSlider = (Slider)root.FindName("TempHotSlider");
            _tempHotVal = (TextBlock)root.FindName("TempHotVal");
            _chkBatterySaver = (CheckBox)root.FindName("ChkBatterySaver");
            _chkIdleDim = (CheckBox)root.FindName("ChkIdleDim");
            _idleDimMinSlider = (Slider)root.FindName("IdleDimMinSlider");
            _idleDimMinVal = (TextBlock)root.FindName("IdleDimMinVal");
            _chkIdleSleep = (CheckBox)root.FindName("ChkIdleSleep");
            _idleMinSlider = (Slider)root.FindName("IdleMinSlider");
            _idleMinVal = (TextBlock)root.FindName("IdleMinVal");
            _chkAutoHideUi = (CheckBox)root.FindName("ChkAutoHideUi");
            _autoHideMinSlider = (Slider)root.FindName("AutoHideMinSlider");
            _autoHideMinVal = (TextBlock)root.FindName("AutoHideMinVal");
            _btnStartup = (Button)root.FindName("BtnStartup");
            _statusToast = (TextBlock)root.FindName("StatusToast");
            var verLbl = root.FindName("VersionLabel") as TextBlock;
            if (verLbl != null) verLbl.Text = "VictusUtilities " + RgbEngine.AppVersion;
            _btnTabBattery = (Button)root.FindName("BtnTabBattery");
            _btnOpenColors = (Button)root.FindName("BtnOpenColors");
            _btnCloseColors = (Button)root.FindName("BtnCloseColors");
            _viewBattery = (Grid)root.FindName("ViewBattery");
            _viewCurated = (Grid)root.FindName("ViewCurated");
            _curatedItems = (StackPanel)root.FindName("CuratedItems");
            _btnCurated = (Button)root.FindName("BtnCurated");
            _btnCloseCurated = (Button)root.FindName("BtnCloseCurated");
            _btnCuratedShuffle = (Button)root.FindName("BtnCuratedShuffle");
            _curatedBar = (StackPanel)root.FindName("CuratedBar");
            _chkCuratedShuffle = (CheckBox)root.FindName("ChkCuratedShuffle");
            _curatedShuffleSlider = (Slider)root.FindName("CuratedShuffleSlider");
            _curatedShuffleVal = (TextBlock)root.FindName("CuratedShuffleVal");
            _txtCuratedShuffle = (TextBlock)root.FindName("TxtCuratedShuffle");
            _battSubHeader = (TextBlock)root.FindName("BattSubHeader");
            _battPctText = (TextBlock)root.FindName("BattPctText");
            _battStatusText = (TextBlock)root.FindName("BattStatusText");
            _battWattsText = (TextBlock)root.FindName("BattWattsText");
            _battVoltsText = (TextBlock)root.FindName("BattVoltsText");
            _battHealthText = (TextBlock)root.FindName("BattHealthText");
            _battFwText = (TextBlock)root.FindName("BattFwText");
            _battStopVal = (TextBlock)root.FindName("BattStopVal");
            _battStartVal = (TextBlock)root.FindName("BattStartVal");
            _battOffMinVal = (TextBlock)root.FindName("BattOffMinVal");
            _battDiagText = (TextBlock)root.FindName("BattDiagText");
            _chkBattLimit = (CheckBox)root.FindName("ChkBattLimit");
            _chkBattBypass = (CheckBox)root.FindName("ChkBattBypass");
            _chkBattRestoreExit = (CheckBox)root.FindName("ChkBattRestoreExit");
            _battStopSlider = (Slider)root.FindName("BattStopSlider");
            _battStartSlider = (Slider)root.FindName("BattStartSlider");
            _battOffMinSlider = (Slider)root.FindName("BattOffMinSlider");
            _btnOffInhibit = (Button)root.FindName("BtnOffInhibit");
            _btnOffHold = (Button)root.FindName("BtnOffHold");
            _btnOffKeep = (Button)root.FindName("BtnOffKeep");
            _btnOffAuto = (Button)root.FindName("BtnOffAuto");
            _btnBattRefresh = (Button)root.FindName("BtnBattRefresh");
            _btnBattSetAuto = (Button)root.FindName("BtnBattSetAuto");
            _btnBattSetInhibit = (Button)root.FindName("BtnBattSetInhibit");
            _btnBattSetHold = (Button)root.FindName("BtnBattSetHold");
            _btnBattResumeLoop = (Button)root.FindName("BtnBattResumeLoop");

            _tabActiveBg = new SolidColorBrush(MediaColor.FromArgb(44, 255, 255, 255));
            _tabClearBg = new SolidColorBrush(MediaColor.FromArgb(0, 255, 255, 255));
            if (_rootShell != null)
            {
                var gt = _rootShell.Resources["CurrentsGlowText"] as LinearGradientBrush;
                if (gt != null && !gt.IsFrozen && gt.GradientStops.Count >= 3)
                {
                    _glowTextStop0 = gt.GradientStops[0]; _glowTextStop1 = gt.GradientStops[1]; _glowTextStop2 = gt.GradientStops[2];
                }
                var sg = _rootShell.Resources["CurrentsSliderGrad"] as LinearGradientBrush;
                if (sg != null && !sg.IsFrozen && sg.GradientStops.Count >= 3)
                {
                    _sliderGradStop0 = sg.GradientStops[0]; _sliderGradStop1 = sg.GradientStops[1]; _sliderGradStop2 = sg.GradientStops[2];
                }
            }
            _tabMutedFg = new SolidColorBrush(MediaColor.FromArgb(170, 255, 255, 255));
            _tabMutedFg.Freeze();
            _currentsTextBrush = root.Resources["CurrentsGlowText"] as System.Windows.Media.Brush;
            _fgLight = _currentsTextBrush ?? System.Windows.Media.Brushes.White;
            _fgDark = new SolidColorBrush(MediaColor.FromRgb(16, 21, 36));
            _fgDark.Freeze();
            _playlistLockRimBrush = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(MediaColor.FromArgb(92, 255, 255, 255), 0.0),
                    new GradientStop(MediaColor.FromArgb(22, 255, 255, 255), 0.5),
                    new GradientStop(MediaColor.FromArgb(52, 255, 255, 255), 1.0)
                },
                new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
            _playlistLockRimBrush.Freeze();
            _rowActiveBg = new SolidColorBrush(MediaColor.FromArgb(62, 255, 255, 255)); _rowActiveBg.Freeze();
            _rowIdleBg = new SolidColorBrush(MediaColor.FromArgb(24, 255, 255, 255)); _rowIdleBg.Freeze();
            _rowActiveBorder = new SolidColorBrush(MediaColor.FromArgb(95, 255, 255, 255)); _rowActiveBorder.Freeze();
            _rowIdleBorder = new SolidColorBrush(MediaColor.FromArgb(28, 255, 255, 255)); _rowIdleBorder.Freeze();

            // Shared 144 Hz Audio-Player-style Contour Glow tile brushes: deep smoky dark center + tight edge spill
            _tileSpillMidStop = new GradientStop(MediaColor.FromArgb(182, 14, 17, 24), 0.78);
            _tileSpillBotStop = new GradientStop(MediaColor.FromArgb(205, 38, 40, 46), 1.0);
            _tileBaseBrush = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(0, 1) };
            _tileBaseBrush.GradientStops.Add(new GradientStop(MediaColor.FromArgb(202, 10, 12, 18), 0.0));
            _tileBaseBrush.GradientStops.Add(new GradientStop(MediaColor.FromArgb(196, 11, 14, 21), 0.62));
            _tileBaseBrush.GradientStops.Add(_tileSpillMidStop);
            _tileBaseBrush.GradientStops.Add(_tileSpillBotStop);

            _tileActiveMidStop = new GradientStop(MediaColor.FromArgb(188, 22, 26, 36), 0.70);
            _tileActiveBotStop = new GradientStop(MediaColor.FromArgb(215, 38, 40, 46), 1.0);
            _tileActiveBaseBrush = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(0, 1) };
            _tileActiveBaseBrush.GradientStops.Add(new GradientStop(MediaColor.FromArgb(208, 13, 16, 24), 0.0));
            _tileActiveBaseBrush.GradientStops.Add(new GradientStop(MediaColor.FromArgb(198, 15, 19, 28), 0.50));
            _tileActiveBaseBrush.GradientStops.Add(_tileActiveMidStop);
            _tileActiveBaseBrush.GradientStops.Add(_tileActiveBotStop);

            _tileEdgeLeftStop = new GradientStop(MediaColor.FromArgb(55, 92, 96, 108), 0.0);
            _tileEdgeRightStop = new GradientStop(MediaColor.FromArgb(55, 38, 40, 46), 1.0);
            _tileContourEdgeBrush = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0.5), EndPoint = new System.Windows.Point(1, 0.5) };
            _tileContourEdgeBrush.GradientStops.Add(_tileEdgeLeftStop);
            _tileContourEdgeBrush.GradientStops.Add(new GradientStop(MediaColor.FromArgb(0, 0, 0, 0), 0.16));
            _tileContourEdgeBrush.GradientStops.Add(new GradientStop(MediaColor.FromArgb(0, 0, 0, 0), 0.84));
            _tileContourEdgeBrush.GradientStops.Add(_tileEdgeRightStop);

            _tileHaloMidStop = new GradientStop(MediaColor.FromArgb(30, 92, 96, 108), 0.45);
            _tileHaloBotStop = new GradientStop(MediaColor.FromArgb(100, 92, 96, 108), 1.0);
            _tileInnerHaloBrush = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(0, 1) };
            _tileInnerHaloBrush.GradientStops.Add(new GradientStop(MediaColor.FromArgb(52, 255, 255, 255), 0.0));
            _tileInnerHaloBrush.GradientStops.Add(_tileHaloMidStop);
            _tileInnerHaloBrush.GradientStops.Add(_tileHaloBotStop);

            _tileRimMidStop = new GradientStop(MediaColor.FromArgb(50, 38, 40, 46), 0.50);
            _tileRimBotStop = new GradientStop(MediaColor.FromArgb(120, 92, 96, 108), 1.0);
            _tileOuterRimBrush = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(0, 1) };
            _tileOuterRimBrush.GradientStops.Add(new GradientStop(MediaColor.FromArgb(64, 255, 255, 255), 0.0));
            _tileOuterRimBrush.GradientStops.Add(_tileRimMidStop);
            _tileOuterRimBrush.GradientStops.Add(_tileRimBotStop);

            // Keep the exact original XAML Live* brushes and GradientStops from FindName() so ALL Category 1 buttons
            // (top 3, transport 3, bottom 3, dock tabs 3, Sync/Done pills, toggles) stay 100% live at 144 Hz (never stuck!).
            if (_rootShell != null)
            {
                _rootShell.Resources["TileBaseBrush"] = _tileBaseBrush;
                _rootShell.Resources["TileOuterRimBrush"] = _tileOuterRimBrush;
                _rootShell.Resources["TileContourEdgeBrush"] = _tileContourEdgeBrush;
                _rootShell.Resources["TileInnerHaloBrush"] = _tileInnerHaloBrush;
                var xamlBtnBg = _rootShell.Resources["LiveBtnBg"] as System.Windows.Media.Brush;
                var xamlBtnRim = _rootShell.Resources["LiveBtnBorder"] as System.Windows.Media.Brush;
                Button[] headerPills = new Button[] { _btnBattRefresh, _btnClosePlaylist, _btnCloseCurated, _btnCloseColors };
                for (int i = 0; i < headerPills.Length; i++)
                {
                    if (headerPills[i] != null)
                    {
                        if (xamlBtnBg != null) headerPills[i].Background = xamlBtnBg;
                        if (xamlBtnRim != null) headerPills[i].BorderBrush = xamlBtnRim;
                    }
                }
            }
            if (!SystemParameters.HighContrast && _rootShell != null)
                UpgradeSoftPanelsToContourGlow(_rootShell);
            _rowSubFg = new SolidColorBrush(MediaColor.FromArgb(165, 255, 255, 255)); _rowSubFg.Freeze();

            if (SystemParameters.HighContrast) ApplyHighContrastFallback();
            else if (SystemParameters.ClientAreaAnimation) InitFluidMotion();

            _btnMin.Click += delegate { Close(); };
            _btnClose.Click += delegate { Close(); };
            _btnTabPlayer.Click += delegate { SwitchTab(0); };
            _btnTabBattery.Click += delegate { SwitchTab(3); RefreshBatteryUi(); };
            _btnOpenColors.Click += delegate { SwitchTab(1); };
            _btnCloseColors.Click += delegate { SwitchTab(0); };
            _btnCurated.Click += delegate { OpenCuratedView(); };
            _btnCuratedShuffle.Click += delegate
            {
                _engine.CuratedShuffle = !_engine.CuratedShuffle;
                _engine.SaveConfig();
                if (_chkCuratedShuffle != null) _chkCuratedShuffle.IsChecked = _engine.CuratedShuffle;
                UpdateModeLabels();
            };
            _chkCuratedShuffle.Checked += delegate { _engine.CuratedShuffle = true; _engine.SaveConfig(); UpdateModeLabels(); };
            _chkCuratedShuffle.Unchecked += delegate { _engine.CuratedShuffle = false; _engine.SaveConfig(); UpdateModeLabels(); };
            _curatedShuffleSlider.ValueChanged += delegate
            {
                if (_curatedShuffleVal == null) return;
                _engine.CuratedShuffleSecs = (int)_curatedShuffleSlider.Value;
                _curatedShuffleVal.Text = FormatShuffleInterval(_engine.CuratedShuffleSecs);
                _engine.SaveConfig();
            };
            _btnCloseCurated.Click += delegate { SwitchTab(0); };
            _btnBattRefresh.Click += delegate { _engine.PollBattery(true); RefreshBatteryUi(); };
            _chkBattLimit.Checked += delegate { if (!_updatingBattUi) { _engine.BattLimiterEnabled = true; _engine.BattManualOverride = false; _engine.SaveConfig(); _engine.PollBattery(true); } };
            _chkBattLimit.Unchecked += delegate { if (!_updatingBattUi) { _engine.BattLimiterEnabled = false; _engine.BattManualOverride = false; _engine.SaveConfig(); _engine.PollBattery(true); } };
            _chkBattBypass.Checked += delegate { if (!_updatingBattUi) { _engine.BattBypassFull = true; _engine.BattManualOverride = false; _engine.SaveConfig(); _engine.PollBattery(true); } };
            _chkBattBypass.Unchecked += delegate { if (!_updatingBattUi) { _engine.BattBypassFull = false; _engine.SaveConfig(); _engine.PollBattery(true); } };
            _chkBattRestoreExit.Checked += delegate { if (!_updatingBattUi) { _engine.BattRestoreAutoOnExit = true; _engine.SaveConfig(); } };
            _chkBattRestoreExit.Unchecked += delegate { if (!_updatingBattUi) { _engine.BattRestoreAutoOnExit = false; _engine.SaveConfig(); } };
            _battStopSlider.ValueChanged += delegate
            {
                if (_updatingBattUi) return;
                int v = Math.Max(50, (int)_battStopSlider.Value);
                if ((int)_battStopSlider.Value != v) { _updatingBattUi = true; _battStopSlider.Value = v; _updatingBattUi = false; }
                _engine.BattStopPct = v;
                if (_engine.BattStartPct >= v) { _engine.BattStartPct = Math.Max(20, v - 5); _battStartSlider.Value = _engine.BattStartPct; }
                _battStopVal.Text = v + "%";
                _battStartVal.Text = _engine.BattStartPct + "%";
                _engine.SaveConfig();
                _engine.PollBattery(true);
            };
            _battStartSlider.ValueChanged += delegate
            {
                if (_updatingBattUi) return;
                int v = (int)_battStartSlider.Value;
                if (v >= _engine.BattStopPct) { v = Math.Max(20, _engine.BattStopPct - 5); _battStartSlider.Value = v; }
                _engine.BattStartPct = v;
                _battStartVal.Text = v + "%";
                _engine.SaveConfig();
                _engine.PollBattery(true);
            };
            _battOffMinSlider.ValueChanged += delegate
            {
                if (_updatingBattUi) return;
                _engine.BattOffMinPct = (int)_battOffMinSlider.Value;
                _battOffMinVal.Text = _engine.BattOffMinPct + "%";
                _engine.SaveConfig();
            };
            _btnOffInhibit.Click += delegate { _engine.BattOffMode = 0; _engine.SaveConfig(); RefreshBatteryUi(); };
            _btnOffHold.Click += delegate { _engine.BattOffMode = 1; _engine.SaveConfig(); RefreshBatteryUi(); };
            _btnOffKeep.Click += delegate { _engine.BattOffMode = 2; _engine.SaveConfig(); RefreshBatteryUi(); };
            _btnOffAuto.Click += delegate { _engine.BattOffMode = 3; _engine.SaveConfig(); RefreshBatteryUi(); };
            _btnBattSetAuto.Click += delegate { _engine.ForceBatteryMode(0x00, "Auto"); RefreshBatteryUi(); };
            _btnBattSetInhibit.Click += delegate { _engine.ForceBatteryMode(0x05, "Inhibit"); RefreshBatteryUi(); };
            _btnBattSetHold.Click += delegate { _engine.ForceBatteryMode(0x03, "Hold"); RefreshBatteryUi(); };
            _btnBattResumeLoop.Click += delegate { _engine.ResumeAutoBatteryLoop(); RefreshBatteryUi(); };
            _engine.BatteryUpdated += delegate { Dispatcher.BeginInvoke(new Action(delegate { RefreshBatteryUi(); })); };
            if (RgbEngine.IsOhmanRunning()) _statusToast.Text = "Ohman detected · Turn off Ohman keyboard lighting so RGB Studio doesn't clash (Battery Doctor is safe).";
            RefreshBatteryUi();
            _btnTabSystem.Click += delegate { SwitchTab(2); };

            _btnPrev.Click += delegate
            {
                int pos = Array.IndexOf(_engine.ModeOrder, _engine.ModeIndex);
                if (pos < 0) pos = 0;
                _engine.ModeIndex = _engine.ModeOrder[(pos + _engine.ModeOrder.Length - 1) % _engine.ModeOrder.Length];
                UpdateModeLabels(); _engine.SaveConfig();
            };
            _btnNext.Click += delegate
            {
                int pos = Array.IndexOf(_engine.ModeOrder, _engine.ModeIndex);
                if (pos < 0) pos = 0;
                _engine.ModeIndex = _engine.ModeOrder[(pos + 1) % _engine.ModeOrder.Length];
                UpdateModeLabels(); _engine.SaveConfig();
            };
            _btnPlayPause.Click += delegate { _engine.Toggle(); };
            _btnTestIcon.Click += OnTestClick;
            _btnPlaylist.Click += delegate { BuildPlaylistRows(); SetActiveView(_viewPlaylist); };
            _btnClosePlaylist.Click += delegate { SwitchTab(0); };
            _btnLockMode.Click += delegate { ToggleLock(_engine.ModeIndex); };

            _speedSlider.ValueChanged += delegate { _engine.Speed = (int)_speedSlider.Value; _speedVal.Text = _engine.Speed.ToString(); _engine.SaveConfig(); };
            _maxBrightSlider.ValueChanged += delegate { _engine.MaxBright = (int)_maxBrightSlider.Value; _maxBrightVal.Text = _engine.MaxBright + "%"; _engine.SaveConfig(); };
            _minBrightSlider.ValueChanged += delegate { _engine.MinBright = (int)_minBrightSlider.Value; _minBrightVal.Text = _engine.MinBright + "%"; _engine.SaveConfig(); };
            _tempCoolSlider.ValueChanged += delegate { _engine.TempCoolVal = (int)_tempCoolSlider.Value; _tempCoolVal.Text = _engine.TempCoolVal + "°C"; _engine.SaveConfig(); };
            _tempHotSlider.ValueChanged += delegate { _engine.TempHotVal = (int)_tempHotSlider.Value; _tempHotVal.Text = _engine.TempHotVal + "°C"; _engine.SaveConfig(); };
            _idleMinSlider.ValueChanged += delegate { _engine.IdleMins = (int)_idleMinSlider.Value; _idleMinVal.Text = _engine.IdleMins + "m"; _engine.SaveConfig(); };

            _btnCyc1.Click += delegate { PickColor(ref _engine.CycColor1); };
            _btnCyc2.Click += delegate { PickColor(ref _engine.CycColor2); };
            _btnCyc3.Click += delegate { PickColor(ref _engine.CycColor3); };
            _chkCyc3.Checked += delegate { _engine.CycUseThree = true; RefreshColorButtons(); _engine.SaveConfig(); };
            _chkCyc3.Unchecked += delegate { _engine.CycUseThree = false; RefreshColorButtons(); _engine.SaveConfig(); };
            _btnKeyCol.Click += delegate { PickColor(ref _engine.KeyColor); };
            _chkKeyRandom.Checked += delegate { _engine.KeyRandom = true; if (_engine.KeyRgbCycle) { _engine.KeyRgbCycle = false; _chkKeyRgbCycle.IsChecked = false; } _engine.SaveConfig(); };
            _chkKeyRandom.Unchecked += delegate { _engine.KeyRandom = false; _engine.SaveConfig(); };
            _chkKeyRgbCycle.Checked += delegate { _engine.KeyRgbCycle = true; if (_engine.KeyRandom) { _engine.KeyRandom = false; _chkKeyRandom.IsChecked = false; } _engine.SaveConfig(); };
            _chkKeyRgbCycle.Unchecked += delegate { _engine.KeyRgbCycle = false; _engine.SaveConfig(); };
            _btnPatternLockCol.Click += delegate { PickColor(ref _engine.PatternLockColor); };
            _chkPatternColorLock.Checked += delegate { _engine.PatternColorLock = true; _engine.SaveConfig(); };
            _chkPatternColorLock.Unchecked += delegate { _engine.PatternColorLock = false; _engine.SaveConfig(); };
            _btnTempCool.Click += delegate { PickColor(ref _engine.TempCoolColor); };
            _btnTempMid.Click += delegate { PickColor(ref _engine.TempMidColor); };
            _btnTempHot.Click += delegate { PickColor(ref _engine.TempHotColor); };
            _chkBatterySaver.Checked += delegate { _engine.BatterySaver = true; _engine.SaveConfig(); };
            _chkBatterySaver.Unchecked += delegate { _engine.BatterySaver = false; _engine.SaveConfig(); };
            _chkIdleSleep.Checked += delegate { _engine.IdleSleep = true; _engine.SaveConfig(); };
            _chkIdleDim.Checked += delegate { _engine.IdleDim = true; _engine.SaveConfig(); };
            _chkIdleDim.Unchecked += delegate { _engine.IdleDim = false; _engine.IsDimmed = false; _engine.SaveConfig(); };
            _idleDimMinSlider.ValueChanged += delegate { _engine.IdleDimMins = (int)_idleDimMinSlider.Value; _idleDimMinVal.Text = _engine.IdleDimMins + "m"; _engine.SaveConfig(); };
            _chkIdleSleep.Unchecked += delegate { _engine.IdleSleep = false; _engine.SaveConfig(); };
            _chkAutoHideUi.Checked += delegate { _engine.AutoHideUi = true; _lastUiActivityTick = Environment.TickCount; _engine.SaveConfig(); };
            _chkAutoHideUi.Unchecked += delegate { _engine.AutoHideUi = false; _engine.SaveConfig(); };
            _autoHideMinSlider.ValueChanged += delegate { _engine.AutoHideMins = (int)_autoHideMinSlider.Value; _autoHideMinVal.Text = _engine.AutoHideMins + "m"; _engine.SaveConfig(); };
            _btnStartup.Click += OnStartupClick;
            var grip = (System.Windows.Controls.Primitives.Thumb)root.FindName("ResizeGrip");
            if (grip != null)
            {
                grip.DragDelta += delegate(object s2, System.Windows.Controls.Primitives.DragDeltaEventArgs e2)
                {
                    double newW = Math.Max(260, Math.Min(460, Width + e2.HorizontalChange));
                    Width = newW;
                    Height = Math.Round(newW * (680.0 / 390.0));
                };
            }
        }

        private void InitFluidMotion()
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            ease.Freeze();
            var dur = new Duration(TimeSpan.FromMilliseconds(140));
            _animHoverIn = new DoubleAnimation(1.06, dur) { EasingFunction = ease }; _animHoverIn.Freeze();
            _animHoverOut = new DoubleAnimation(1.0, dur) { EasingFunction = ease }; _animHoverOut.Freeze();
            _animPressIn = new DoubleAnimation(0.93, new Duration(TimeSpan.FromMilliseconds(85))) { EasingFunction = ease }; _animPressIn.Freeze();
            _animPressOut = new DoubleAnimation(1.06, dur) { EasingFunction = ease }; _animPressOut.Freeze();
            _animThumbIn = new DoubleAnimation(1.18, dur) { EasingFunction = ease }; _animThumbIn.Freeze();
            _animThumbOut = new DoubleAnimation(1.0, dur) { EasingFunction = ease }; _animThumbOut.Freeze();

            Button[] motionBtns = new[]
            {
                _btnMin, _btnClose, _btnPrev, _btnPlayPause, _btnNext, _btnTestIcon,
                _btnPlaylist, _btnClosePlaylist, _btnLockMode, _btnTabPlayer, _btnTabBattery, _btnTabSystem,
                _btnCyc1, _btnCyc2, _btnCyc3, _btnKeyCol, _btnPatternLockCol, _btnTempCool, _btnTempMid, _btnTempHot, _btnStartup
            };
            foreach (var b in motionBtns) AttachButtonMotion(b);

            StartFlowingGradients();
            Loaded += delegate
            {
                Slider[] sliders = new[] { _speedSlider, _maxBrightSlider, _minBrightSlider, _tempCoolSlider, _tempHotSlider, _idleDimMinSlider, _idleMinSlider, _autoHideMinSlider };
                foreach (var s in sliders) AttachThumbMotion(s);
            };
        }

        private void StartFlowingGradients()
        {
            if (_rootShell == null) return;
            var flowEase = new SineEase { EasingMode = EasingMode.EaseInOut };
            flowEase.Freeze();
            var flowDur = new Duration(TimeSpan.FromSeconds(6.5));

            var textBrush = _rootShell.Resources["CurrentsGlowText"] as LinearGradientBrush;
            if (textBrush != null && !textBrush.IsFrozen)
            {
                var pStart = new PointAnimation(new System.Windows.Point(-0.35, 0.0), new System.Windows.Point(0.35, 0.35), flowDur)
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = flowEase };
                var pEnd = new PointAnimation(new System.Windows.Point(1.0, 0.35), new System.Windows.Point(1.65, 0.0), flowDur)
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = flowEase };
                textBrush.BeginAnimation(LinearGradientBrush.StartPointProperty, pStart);
                textBrush.BeginAnimation(LinearGradientBrush.EndPointProperty, pEnd);
            }

            var sliderBrush = _rootShell.Resources["CurrentsSliderGrad"] as LinearGradientBrush;
            if (sliderBrush != null && !sliderBrush.IsFrozen)
            {
                var sStart = new PointAnimation(new System.Windows.Point(-0.4, 0.5), new System.Windows.Point(0.25, 0.5), flowDur)
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = flowEase };
                var sEnd = new PointAnimation(new System.Windows.Point(1.0, 0.5), new System.Windows.Point(1.6, 0.5), flowDur)
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = flowEase };
                sliderBrush.BeginAnimation(LinearGradientBrush.StartPointProperty, sStart);
                sliderBrush.BeginAnimation(LinearGradientBrush.EndPointProperty, sEnd);
            }
        }

        private void AttachButtonMotion(Button b)
        {
            if (b == null) return;
            b.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
            var tf = new ScaleTransform(1.0, 1.0);
            b.RenderTransform = tf;
            b.MouseEnter += delegate { tf.BeginAnimation(ScaleTransform.ScaleXProperty, _animHoverIn); tf.BeginAnimation(ScaleTransform.ScaleYProperty, _animHoverIn); };
            b.MouseLeave += delegate { tf.BeginAnimation(ScaleTransform.ScaleXProperty, _animHoverOut); tf.BeginAnimation(ScaleTransform.ScaleYProperty, _animHoverOut); };
            b.PreviewMouseLeftButtonDown += delegate { tf.BeginAnimation(ScaleTransform.ScaleXProperty, _animPressIn); tf.BeginAnimation(ScaleTransform.ScaleYProperty, _animPressIn); };
            b.PreviewMouseLeftButtonUp += delegate
            {
                var anim = b.IsMouseOver ? _animPressOut : _animHoverOut;
                tf.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                tf.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            };
        }

        private void AttachThumbMotion(Slider s)
        {
            if (s == null) return;
            s.ApplyTemplate();
            var track = s.Template.FindName("PART_Track", s) as System.Windows.Controls.Primitives.Track;
            if (track == null || track.Thumb == null) return;
            var th = track.Thumb;
            th.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
            var tf = new ScaleTransform(1.0, 1.0);
            th.RenderTransform = tf;
            th.MouseEnter += delegate { tf.BeginAnimation(ScaleTransform.ScaleXProperty, _animThumbIn); tf.BeginAnimation(ScaleTransform.ScaleYProperty, _animThumbIn); };
            th.MouseLeave += delegate { if (!th.IsDragging) { tf.BeginAnimation(ScaleTransform.ScaleXProperty, _animThumbOut); tf.BeginAnimation(ScaleTransform.ScaleYProperty, _animThumbOut); } };
            th.DragStarted += delegate { tf.BeginAnimation(ScaleTransform.ScaleXProperty, _animThumbIn); tf.BeginAnimation(ScaleTransform.ScaleYProperty, _animThumbIn); };
            th.DragCompleted += delegate { if (!th.IsMouseOver) { tf.BeginAnimation(ScaleTransform.ScaleXProperty, _animThumbOut); tf.BeginAnimation(ScaleTransform.ScaleYProperty, _animThumbOut); } };
        }

        private void ApplyHighContrastFallback()
        {
            if (_rootShell != null)
            {
                _rootShell.Background = System.Windows.SystemColors.WindowBrush;
                _rootShell.Resources["LiveBtnBorder"] = System.Windows.SystemColors.WindowTextBrush;
                _rootShell.Resources["LiveBtnBg"] = System.Windows.SystemColors.ControlBrush;
                _rootShell.Resources["LiveInnerRimBrush"] = System.Windows.SystemColors.WindowTextBrush;
            }
            if (_currentsCanvas != null) _currentsCanvas.Visibility = Visibility.Collapsed;
            if (_orbLensImage != null) _orbLensImage.Visibility = Visibility.Collapsed;
            if (_ambientOrb != null) { _ambientOrb.Effect = null; _ambientOrb.BorderBrush = System.Windows.SystemColors.WindowTextBrush; }
            if (_orbSmokeBase != null) _orbSmokeBase.Fill = System.Windows.SystemColors.ControlBrush;
            if (_playlistScroll != null) _playlistScroll.OpacityMask = null;
            if (_colorsScroll != null) _colorsScroll.OpacityMask = null;

            Button[] hcBtns = new[] { _btnMin, _btnClose, _btnPrev, _btnPlayPause, _btnNext, _btnTestIcon, _btnPlaylist, _btnClosePlaylist, _btnLockMode };
            foreach (var b in hcBtns)
            {
                if (b != null) { b.Background = System.Windows.SystemColors.ControlBrush; b.Foreground = System.Windows.SystemColors.ControlTextBrush; }
            }
        }

        private void SyncFromEngine()
        {
            _speedSlider.Value = _engine.Speed; _speedVal.Text = _engine.Speed.ToString();
            _maxBrightSlider.Value = _engine.MaxBright; _maxBrightVal.Text = _engine.MaxBright + "%";
            _minBrightSlider.Value = _engine.MinBright; _minBrightVal.Text = _engine.MinBright + "%";
            _chkCyc3.IsChecked = _engine.CycUseThree;
            _chkKeyRandom.IsChecked = _engine.KeyRandom;
            _chkKeyRgbCycle.IsChecked = _engine.KeyRgbCycle;
            if (_chkCuratedShuffle != null) _chkCuratedShuffle.IsChecked = _engine.CuratedShuffle;
            if (_curatedShuffleSlider != null) _curatedShuffleSlider.Value = _engine.CuratedShuffleSecs;
            if (_curatedShuffleVal != null) _curatedShuffleVal.Text = FormatShuffleInterval(_engine.CuratedShuffleSecs);
            _chkPatternColorLock.IsChecked = _engine.PatternColorLock;
            _tempCoolSlider.Value = _engine.TempCoolVal; _tempCoolVal.Text = _engine.TempCoolVal + "°C";
            _tempHotSlider.Value = _engine.TempHotVal; _tempHotVal.Text = _engine.TempHotVal + "°C";
            _chkBatterySaver.IsChecked = _engine.BatterySaver;
            _chkIdleDim.IsChecked = _engine.IdleDim;
            _idleDimMinSlider.Value = _engine.IdleDimMins; _idleDimMinVal.Text = _engine.IdleDimMins + "m";
            _chkIdleSleep.IsChecked = _engine.IdleSleep;
            _idleMinSlider.Value = _engine.IdleMins; _idleMinVal.Text = _engine.IdleMins + "m";
            _chkAutoHideUi.IsChecked = _engine.AutoHideUi;
            _autoHideMinSlider.Value = _engine.AutoHideMins; _autoHideMinVal.Text = _engine.AutoHideMins + "m";
            _dispR = _engine.TargetR; _dispG = _engine.TargetG; _dispB = _engine.TargetB;
            UpdateModeLabels();
            UpdatePlayState();
            RefreshColorButtons();
            ApplyLiveGlowColors(_engine.TargetR, _engine.TargetG, _engine.TargetB, _engine.IsRunning && !_engine.IsSleeping);
        }

        private void ToggleLock(int idx)
        {
            _engine.LockedModeIndex = (_engine.LockedModeIndex == idx) ? -1 : idx;
            _engine.SaveConfig();
            UpdateModeLabels();
            if (_viewPlaylist.Visibility == Visibility.Visible) BuildPlaylistRows();
        }

        private void UpdateModeLabels()
        {
            _modeTitleText.Text = RgbEngine.ModeNames[_engine.ModeIndex];
            _modeSubText.Text = RgbEngine.ModeSubtitles[_engine.ModeIndex];
            bool isCuratedHere = IsCuratedIndex(_engine.ModeIndex);
            if (_curatedBar != null) _curatedBar.Visibility = isCuratedHere ? Visibility.Visible : Visibility.Collapsed;
            if (_btnCuratedShuffle != null)
            {
                _btnCuratedShuffle.Background = _engine.CuratedShuffle
                    ? (System.Windows.Media.Brush)MakeGlassCapsuleBrush(52, 211, 153, 105)
                    : (System.Windows.Media.Brush)new SolidColorBrush(MediaColor.FromArgb(42, 255, 255, 255));
                if (_txtCuratedShuffle != null) _txtCuratedShuffle.Text = _engine.CuratedShuffle ? "Shuffle ON" : "Shuffle";
            }
            bool isLockedHere = (_engine.LockedModeIndex == _engine.ModeIndex);
            if (_iconLock != null)
                _iconLock.Fill = new SolidColorBrush(isLockedHere ? MediaColor.FromRgb(96, 165, 250) : MediaColor.FromArgb(145, 255, 255, 255));
            if (_playlistLockHint != null)
                _playlistLockHint.Text = (_engine.LockedModeIndex >= 0)
                    ? "Startup locked to: " + RgbEngine.ModeNames[_engine.LockedModeIndex]
                    : "Click to play · Drag to reorder · Tap lock to pin";
        }

        private static readonly int[] CuratedIndices = new int[] { 10, 11, 12, 13, 14, 15, 16, 17 };

        private static bool IsCuratedIndex(int idx)
        {
            for (int i = 0; i < CuratedIndices.Length; i++) if (CuratedIndices[i] == idx) return true;
            return false;
        }

        private static LinearGradientBrush GetCuratedGradient(int idx)
        {
            MediaColor c1 = MediaColor.FromRgb(110, 145, 255);
            MediaColor c2 = MediaColor.FromRgb(175, 95, 255);
            if (idx == 10) { c1 = MediaColor.FromRgb(30, 215, 150); c2 = MediaColor.FromRgb(135, 85, 245); }
            else if (idx == 11) { c1 = MediaColor.FromRgb(255, 45, 165); c2 = MediaColor.FromRgb(0, 225, 255); }
            else if (idx == 12) { c1 = MediaColor.FromRgb(16, 185, 129); c2 = MediaColor.FromRgb(110, 245, 195); }
            else if (idx == 13) { c1 = MediaColor.FromRgb(255, 125, 25); c2 = MediaColor.FromRgb(255, 210, 55); }
            else if (idx == 14) { c1 = MediaColor.FromRgb(14, 165, 233); c2 = MediaColor.FromRgb(67, 56, 202); }
            else if (idx == 15) { c1 = MediaColor.FromRgb(234, 88, 12); c2 = MediaColor.FromRgb(120, 40, 25); }
            else if (idx == 16) { c1 = MediaColor.FromRgb(244, 114, 182); c2 = MediaColor.FromRgb(99, 102, 241); }
            else if (idx == 17) { c1 = MediaColor.FromRgb(168, 85, 247); c2 = MediaColor.FromRgb(56, 189, 248); }
            var lg = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(1, 0) };
            lg.GradientStops.Add(new GradientStop(c1, 0.0));
            lg.GradientStops.Add(new GradientStop(c2, 1.0));
            lg.Freeze();
            return lg;
        }

        private void BuildCuratedRows()
        {
            if (_curatedItems == null) return;
            _curatedItems.Children.Clear();
            bool hc = SystemParameters.HighContrast;
            for (int i = 0; i < CuratedIndices.Length; i++)
            {
                int idx = CuratedIndices[i];
                bool active = (_engine.ModeIndex == idx);
                bool locked = (_engine.LockedModeIndex == idx);
                var liveBtnBg = (_rootShell != null && !hc) ? (System.Windows.Media.Brush)_rootShell.Resources["LiveBtnBg"] : null;
                var liveBtnBorder = (_rootShell != null && !hc) ? (System.Windows.Media.Brush)_rootShell.Resources["LiveBtnBorder"] : null;
                var liveTransBg = (_rootShell != null && !hc) ? (System.Windows.Media.Brush)_rootShell.Resources["LiveTransportBg"] : null;
                var liveTransBorder = (_rootShell != null && !hc) ? (System.Windows.Media.Brush)_rootShell.Resources["LiveTransportBorder"] : null;
                var liveInnerRim = (_rootShell != null && !hc) ? (System.Windows.Media.Brush)_rootShell.Resources["LiveInnerRimBrush"] : null;
                var liveInnerShine = (_rootShell != null && !hc) ? (System.Windows.Media.Brush)_rootShell.Resources["LiveInnerShineBrush"] : null;

                var row = new Border
                {
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(0),
                    Margin = new Thickness(0, 0, 0, 7),
                    BorderThickness = new Thickness(1),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Background = hc
                        ? (active ? System.Windows.SystemColors.HighlightBrush : System.Windows.SystemColors.ControlBrush)
                        : (active ? ((System.Windows.Media.Brush)_tileActiveBaseBrush ?? _rowActiveBg) : ((System.Windows.Media.Brush)_tileBaseBrush ?? _rowIdleBg)),
                    BorderBrush = hc
                        ? System.Windows.SystemColors.WindowTextBrush
                        : ((System.Windows.Media.Brush)_tileOuterRimBrush ?? (active ? _rowActiveBorder : _rowIdleBorder))
                };
                var g = new Grid { Margin = new Thickness(12, 10, 10, 10) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var swatch = new Border
                {
                    Width = 28,
                    Height = 16,
                    CornerRadius = new CornerRadius(8),
                    Margin = new Thickness(0, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = GetCuratedGradient(idx),
                    BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(MediaColor.FromArgb(110, 255, 255, 255))
                };
                Grid.SetColumn(swatch, 0);
                g.Children.Add(swatch);

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock { Text = RgbEngine.ModeNames[idx], FontSize = 13, FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold, Foreground = System.Windows.Media.Brushes.White });
                info.Children.Add(new TextBlock { Text = RgbEngine.ModeSubtitles[idx], FontSize = 10.5, Foreground = new SolidColorBrush(MediaColor.FromArgb(170, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis });
                Grid.SetColumn(info, 1);
                g.Children.Add(info);

                var lockBtn = new Button
                {
                    Content = locked ? "★" : "☆",
                    Width = 26,
                    Height = 26,
                    FontSize = 13,
                    Margin = new Thickness(6, 0, 0, 0),
                    Foreground = locked ? new SolidColorBrush(MediaColor.FromRgb(251, 191, 36)) : new SolidColorBrush(MediaColor.FromArgb(150, 255, 255, 255)),
                    Background = System.Windows.Media.Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    ToolTip = locked ? "Unlock startup preset" : "Lock as startup preset"
                };
                lockBtn.Click += delegate(object s2, RoutedEventArgs e2)
                {
                    e2.Handled = true;
                    _engine.LockedModeIndex = (_engine.LockedModeIndex == idx) ? -1 : idx;
                    _engine.SaveConfig();
                    UpdateModeLabels();
                    BuildCuratedRows();
                };
                Grid.SetColumn(lockBtn, 2);
                g.Children.Add(lockBtn);

                var rowWrap = new Grid();
                if (!hc && _tileContourEdgeBrush != null && _tileInnerHaloBrush != null)
                {
                    rowWrap.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(13),
                        Background = _tileContourEdgeBrush,
                        Opacity = active ? 0.92 : 0.62,
                        IsHitTestVisible = false
                    });
                    rowWrap.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(13),
                        Margin = new Thickness(1),
                        BorderThickness = new Thickness(2.2),
                        BorderBrush = _tileInnerHaloBrush,
                        Opacity = active ? 0.80 : 0.50,
                        IsHitTestVisible = false
                    });
                }
                rowWrap.Children.Add(g);
                row.Child = rowWrap;
                var cNormalBorder = row.BorderBrush;
                if (!hc)
                {
                    row.MouseEnter += delegate { row.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(185, 255, 255, 255)); };
                    row.MouseLeave += delegate { row.BorderBrush = cNormalBorder; };
                }
                row.MouseLeftButtonUp += delegate
                {
                    _engine.ModeIndex = idx;
                    _engine.SaveConfig();
                    UpdateModeLabels();
                    BuildCuratedRows();
                };
                AttachFluidPress(row);
                _curatedItems.Children.Add(row);
            }
        }

        private static bool IsInsideButton(DependencyObject src)
        {
            DependencyObject cur = src;
            while (cur != null)
            {
                if (cur is Button) return true;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private void AnimatePlaylistGap(int srcVisIdx, int hoverVisIdx, double slotPitch, bool animate)
        {
            for (int c = 0; c < _playlistItems.Children.Count; c++)
            {
                if (c == srcVisIdx) continue; // dragged row follows cursor 1:1
                var child = _playlistItems.Children[c] as Border;
                if (child == null) continue;
                var tg = child.RenderTransform as TransformGroup;
                if (tg == null || tg.Children.Count < 2) continue;
                var shift = tg.Children[1] as TranslateTransform;
                if (shift == null) continue;

                double targetY = 0.0;
                if (hoverVisIdx >= 0 && srcVisIdx >= 0)
                {
                    if (srcVisIdx < hoverVisIdx && c > srcVisIdx && c <= hoverVisIdx) targetY = -slotPitch;
                    else if (srcVisIdx > hoverVisIdx && c >= hoverVisIdx && c < srcVisIdx) targetY = slotPitch;
                }
                if (animate)
                {
                    var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetY, new Duration(TimeSpan.FromMilliseconds(170))) { EasingFunction = ease });
                }
                else
                {
                    shift.BeginAnimation(TranslateTransform.YProperty, null);
                    shift.Y = targetY;
                }
            }
        }

        private void FinishPlaylistDrag(bool commit)
        {
            Border row = _dragRow;
            int srcPos = _dragSourcePos;
            int srcVis = _dragSourceVis;
            int dstVis = _dragHoverVis;
            bool wasDragging = _isDraggingPlaylist;

            _isDraggingPlaylist = false;
            _dragRow = null;
            _dragSourcePos = -1;
            _dragSourceVis = -1;
            _dragHoverVis = -1;

            if (row != null)
            {
                try { if (row.IsMouseCaptured) row.ReleaseMouseCapture(); } catch { }
                Panel.SetZIndex(row, 0);
                row.Opacity = 1.0;
                if (!SystemParameters.HighContrast)
                    row.BorderBrush = (System.Windows.Media.Brush)(_tileOuterRimBrush ?? (_rootShell != null ? _rootShell.Resources["LiveBtnBorder"] : System.Windows.Media.Brushes.White));
            }

            if (!wasDragging) return;

            int count = _playlistItems.Children.Count;
            if (commit && count > 0 && dstVis >= 0 && dstVis < count && dstVis != srcVis)
            {
                var dstChild = _playlistItems.Children[dstVis] as Border;
                if (dstChild != null && (dstChild.Tag is int))
                {
                    int dstPos = (int)dstChild.Tag;
                    if (srcPos >= 0 && srcPos < _engine.ModeOrder.Length && dstPos >= 0 && dstPos < _engine.ModeOrder.Length && srcPos != dstPos)
                    {
                        int moved = _engine.ModeOrder[srcPos];
                        if (srcPos < dstPos)
                            for (int k = srcPos; k < dstPos; k++) _engine.ModeOrder[k] = _engine.ModeOrder[k + 1];
                        else
                            for (int k = srcPos; k > dstPos; k--) _engine.ModeOrder[k] = _engine.ModeOrder[k - 1];
                        _engine.ModeOrder[dstPos] = moved;
                        _justDroppedPos = dstPos;
                        _engine.SaveConfig();
                        BuildPlaylistRows();
                        return;
                    }
                }
            }

            bool animate = SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
            AnimatePlaylistGap(-1, -1, 0, animate);
            if (row != null)
            {
                var tg = row.RenderTransform as TransformGroup;
                if (tg != null && tg.Children.Count >= 2)
                {
                    var rs = tg.Children[0] as ScaleTransform;
                    var ry = tg.Children[1] as TranslateTransform;
                    if (animate && rs != null && ry != null)
                    {
                        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                        var dur = new Duration(TimeSpan.FromMilliseconds(160));
                        ry.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, dur) { EasingFunction = ease });
                        rs.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
                        rs.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
                    }
                    else
                    {
                        if (ry != null) { ry.BeginAnimation(TranslateTransform.YProperty, null); ry.Y = 0.0; }
                        if (rs != null) { rs.BeginAnimation(ScaleTransform.ScaleXProperty, null); rs.BeginAnimation(ScaleTransform.ScaleYProperty, null); rs.ScaleX = 1.0; rs.ScaleY = 1.0; }
                    }
                }
            }
        }

        private void BuildPlaylistRows()
        {
            bool hc = SystemParameters.HighContrast;
            _playlistItems.Children.Clear();
            bool addedCurated = false;
            for (int i = 0; i < _engine.ModeOrder.Length; i++)
            {
                int orderPos = i;
                int idx = _engine.ModeOrder[i];
                bool isCuratedSlot = IsCuratedIndex(idx);
                if (isCuratedSlot)
                {
                    if (addedCurated) continue;
                    addedCurated = true;
                }
                bool active = isCuratedSlot ? IsCuratedIndex(_engine.ModeIndex) : (_engine.ModeIndex == idx);
                bool locked = isCuratedSlot ? IsCuratedIndex(_engine.LockedModeIndex) : (_engine.LockedModeIndex == idx);

                var liveBtnBg = (_rootShell != null && !hc) ? (System.Windows.Media.Brush)_rootShell.Resources["LiveBtnBg"] : null;
                var liveBtnBorder = (_rootShell != null && !hc) ? (System.Windows.Media.Brush)_rootShell.Resources["LiveBtnBorder"] : null;
                var liveTransBg = (_rootShell != null && !hc) ? (System.Windows.Media.Brush)_rootShell.Resources["LiveTransportBg"] : null;
                var liveTransBorder = (_rootShell != null && !hc) ? (System.Windows.Media.Brush)_rootShell.Resources["LiveTransportBorder"] : null;
                var liveInnerRim = (_rootShell != null && !hc) ? (System.Windows.Media.Brush)_rootShell.Resources["LiveInnerRimBrush"] : null;
                var liveInnerShine = (_rootShell != null && !hc) ? (System.Windows.Media.Brush)_rootShell.Resources["LiveInnerShineBrush"] : null;

                var row = new Border
                {
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(0),
                    Margin = new Thickness(0, 0, 0, 6),
                    Background = hc
                        ? (active ? System.Windows.SystemColors.HighlightBrush : System.Windows.SystemColors.ControlBrush)
                        : (active ? ((System.Windows.Media.Brush)_tileActiveBaseBrush ?? _rowActiveBg) : ((System.Windows.Media.Brush)_tileBaseBrush ?? _rowIdleBg)),
                    BorderBrush = hc
                        ? System.Windows.SystemColors.WindowTextBrush
                        : ((System.Windows.Media.Brush)_tileOuterRimBrush ?? (active ? _rowActiveBorder : _rowIdleBorder)),
                    BorderThickness = new Thickness(1),
                    Cursor = System.Windows.Input.Cursors.Hand
                };

                var g = new Grid { Margin = new Thickness(12, 9, 10, 9) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                string rowTitle = isCuratedSlot ? "Curated Patterns" : RgbEngine.ModeNames[idx];
                string rowSubtitle = isCuratedSlot
                    ? (active ? (RgbEngine.ModeNames[_engine.ModeIndex] + " · " + CuratedIndices.Length + " gradient presets") : (CuratedIndices.Length + " gradient presets"))
                    : RgbEngine.ModeSubtitles[idx];
                textStack.Children.Add(new TextBlock
                {
                    Text = (active ? "▶  " : "") + rowTitle,
                    FontSize = 13,
                    FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold,
                    Foreground = hc ? (active ? System.Windows.SystemColors.HighlightTextBrush : System.Windows.SystemColors.ControlTextBrush) : (_currentsTextBrush ?? System.Windows.Media.Brushes.White)
                });
                textStack.Children.Add(new TextBlock
                {
                    Text = rowSubtitle,
                    FontSize = 11,
                    Foreground = hc ? (active ? System.Windows.SystemColors.HighlightTextBrush : System.Windows.SystemColors.ControlTextBrush) : (System.Windows.Media.Brush)_rowSubFg,
                    Margin = new Thickness(0, 1, 0, 0)
                });
                Grid.SetColumn(textStack, 0);
                g.Children.Add(textStack);

                var lockBtn = new Button
                {
                    Width = 30, Height = 30,
                    ToolTip = locked ? "Unlock startup preset" : "Lock as startup preset",
                    Background = locked
                        ? (System.Windows.Media.Brush)MakeGlassCapsuleBrush(59, 130, 246, 92)
                        : new SolidColorBrush(MediaColor.FromArgb(20, 255, 255, 255)),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                var lockTmpl = new ControlTemplate(typeof(Button));
                var lockBd = new FrameworkElementFactory(typeof(Border));
                lockBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(15));
                lockBd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
                lockBd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
                lockBd.SetValue(Border.BorderBrushProperty, (System.Windows.Media.Brush)_playlistLockRimBrush ?? System.Windows.Media.Brushes.White);
                var lockGrid = new FrameworkElementFactory(typeof(Grid));
                if (!hc)
                {
                    var lockLens = new FrameworkElementFactory(typeof(Border));
                    lockLens.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
                    lockLens.SetValue(Border.MarginProperty, new Thickness(1));
                    lockLens.SetValue(Border.BorderThicknessProperty, new Thickness(1));
                    lockLens.SetValue(Border.BorderBrushProperty, liveInnerRim ?? ((System.Windows.Media.Brush)_playlistLockRimBrush ?? System.Windows.Media.Brushes.White));
                    if (liveInnerShine != null) lockLens.SetValue(Border.BackgroundProperty, liveInnerShine);
                    lockLens.SetValue(UIElement.IsHitTestVisibleProperty, false);
                    lockGrid.AppendChild(lockLens);
                }
                var lockIcon = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
                lockIcon.SetValue(System.Windows.Shapes.Path.DataProperty, System.Windows.Media.Geometry.Parse("M 4 7 V 5 A 4 4 0 0 1 12 5 V 7 H 13 A 1 1 0 0 1 14 8 V 14 A 1 1 0 0 1 13 15 H 3 A 1 1 0 0 1 2 14 V 8 A 1 1 0 0 1 3 7 Z M 6 7 H 10 V 5 A 2 2 0 0 0 6 5 Z"));
                lockIcon.SetValue(System.Windows.Shapes.Path.FillProperty, new SolidColorBrush(locked ? Colors.White : MediaColor.FromArgb(110, 255, 255, 255)));
                lockIcon.SetValue(FrameworkElement.WidthProperty, 12.0);
                lockIcon.SetValue(FrameworkElement.HeightProperty, 14.0);
                lockIcon.SetValue(System.Windows.Shapes.Path.StretchProperty, Stretch.Uniform);
                lockGrid.AppendChild(lockIcon);
                lockBd.AppendChild(lockGrid);
                lockTmpl.VisualTree = lockBd;
                lockBtn.Template = lockTmpl;

                lockBtn.Click += delegate(object sender2, RoutedEventArgs e2)
                {
                    e2.Handled = true;
                    if (isCuratedSlot)
                        ToggleLock(locked ? _engine.LockedModeIndex : (active ? _engine.ModeIndex : idx));
                    else
                        ToggleLock(idx);
                };
                Grid.SetColumn(lockBtn, 1);
                g.Children.Add(lockBtn);

                var rowScale = new ScaleTransform(1.0, 1.0);
                var rowShift = new TranslateTransform(0.0, 0.0);
                var rowTf = new TransformGroup();
                rowTf.Children.Add(rowScale);
                rowTf.Children.Add(rowShift);
                row.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
                row.RenderTransform = rowTf;

                var normalBorder = row.BorderBrush;
                bool animate = SystemParameters.ClientAreaAnimation && !hc;

                if (animate && _justDroppedPos == orderPos)
                {
                    _justDroppedPos = -1;
                    rowScale.ScaleX = 1.045;
                    rowScale.ScaleY = 1.045;
                    var settle = new DoubleAnimation(1.0, new Duration(TimeSpan.FromMilliseconds(180)))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    rowScale.BeginAnimation(ScaleTransform.ScaleXProperty, settle);
                    rowScale.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
                }

                var rowWrap = new Grid();
                if (!hc && _tileContourEdgeBrush != null && _tileInnerHaloBrush != null)
                {
                    rowWrap.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(11),
                        Background = _tileContourEdgeBrush,
                        Opacity = active ? 1.0 : 0.42,
                        IsHitTestVisible = false
                    });
                    rowWrap.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(11),
                        Margin = new Thickness(1),
                        BorderThickness = new Thickness(active ? 2.6 : 1.6),
                        BorderBrush = _tileInnerHaloBrush,
                        Opacity = active ? 0.95 : 0.36,
                        IsHitTestVisible = false
                    });
                }
                rowWrap.Children.Add(g);
                row.Child = rowWrap;
                if (!hc)
                {
                    row.MouseEnter += delegate { if (!_isDraggingPlaylist) row.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(185, 255, 255, 255)); };
                    row.MouseLeave += delegate { if (!_isDraggingPlaylist) row.BorderBrush = normalBorder; };
                }
                row.AllowDrop = false;
                row.Tag = orderPos;
                row.PreviewMouseLeftButtonDown += delegate(object s2, System.Windows.Input.MouseButtonEventArgs e2)
                {
                    if (IsInsideButton(e2.OriginalSource as DependencyObject)) return;
                    _dragStartPt = e2.GetPosition(_playlistItems);
                    _dragStartY = _dragStartPt.Y;
                    _dragRow = row;
                    _dragSourcePos = orderPos;
                    _dragSourceVis = _playlistItems.Children.IndexOf(row);
                    _dragHoverVis = _dragSourceVis;
                    _dragSlotPitch = (row.ActualHeight > 20 ? row.ActualHeight : 54.0) + 6.0;
                    _isDraggingPlaylist = false;
                };
                row.MouseMove += delegate(object s2, System.Windows.Input.MouseEventArgs e2)
                {
                    if (_dragRow != row || e2.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
                    double curY = e2.GetPosition(_playlistItems).Y;
                    double dy = curY - _dragStartY;

                    if (!_isDraggingPlaylist)
                    {
                        if (Math.Abs(dy) <= 5.0) return;
                        _isDraggingPlaylist = true;
                        _dragSourceVis = _playlistItems.Children.IndexOf(row);
                        _dragHoverVis = _dragSourceVis;
                        _dragSlotPitch = (row.ActualHeight > 20 ? row.ActualHeight : 54.0) + 6.0;
                        row.CaptureMouse();
                        Panel.SetZIndex(row, 100);
                        row.Opacity = 0.96;
                        if (!hc) row.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(205, 255, 255, 255));
                        rowShift.BeginAnimation(TranslateTransform.YProperty, null);
                        if (animate)
                        {
                            var lift = new DoubleAnimation(1.035, new Duration(TimeSpan.FromMilliseconds(110))) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                            rowScale.BeginAnimation(ScaleTransform.ScaleXProperty, lift);
                            rowScale.BeginAnimation(ScaleTransform.ScaleYProperty, lift);
                        }
                    }

                    int count = _playlistItems.Children.Count;
                    double minDy = -_dragSourceVis * _dragSlotPitch;
                    double maxDy = (count - 1 - _dragSourceVis) * _dragSlotPitch;
                    if (dy < minDy) dy = minDy;
                    if (dy > maxDy) dy = maxDy;
                    rowShift.Y = dy;

                    int targetVis = _dragSourceVis + (int)Math.Round(dy / _dragSlotPitch);
                    if (targetVis < 0) targetVis = 0;
                    if (targetVis >= count) targetVis = count - 1;
                    if (targetVis != _dragHoverVis)
                    {
                        _dragHoverVis = targetVis;
                        AnimatePlaylistGap(_dragSourceVis, _dragHoverVis, _dragSlotPitch, animate);
                    }
                };
                row.MouseLeftButtonUp += delegate(object s2, System.Windows.Input.MouseButtonEventArgs e2)
                {
                    if (_dragRow != row) return;
                    if (_isDraggingPlaylist)
                    {
                        e2.Handled = true;
                        FinishPlaylistDrag(true);
                        return;
                    }
                    FinishPlaylistDrag(false);
                    _engine.ModeIndex = isCuratedSlot ? (active ? _engine.ModeIndex : idx) : idx;
                    _engine.SaveConfig();
                    UpdateModeLabels();
                    BuildPlaylistRows();
                };
                row.LostMouseCapture += delegate
                {
                    if (_dragRow == row && _isDraggingPlaylist)
                        FinishPlaylistDrag(true);
                };
                _playlistItems.Children.Add(row);
            }
        }

        private void UpdatePlayState()
        {
            _iconPlay.Visibility = _engine.IsRunning ? Visibility.Collapsed : Visibility.Visible;
            _iconPause.Visibility = _engine.IsRunning ? Visibility.Visible : Visibility.Collapsed;
            if (!_engine.IsRunning)
            {
                _metaText.Text = "WMI · 1-Zone RGB · Paused";
                bool hc = SystemParameters.HighContrast;
                byte pr = _hasActiveColor ? (byte)Math.Max(0, Math.Min(255, Math.Round(_dispR))) : (byte)56;
                byte pg = _hasActiveColor ? (byte)Math.Max(0, Math.Min(255, Math.Round(_dispG))) : (byte)64;
                byte pb = _hasActiveColor ? (byte)Math.Max(0, Math.Min(255, Math.Round(_dispB))) : (byte)82;
                // Keep a solid frosted opacity floor when paused so bright warm wallpaper never bleeds through as amber
                byte pa = _hasActiveColor ? Math.Max((byte)184, _lastActiveOrbAlpha) : (byte)192;
                var pausedOrbCol = hc ? System.Windows.SystemColors.ControlColor : MediaColor.FromArgb(pa, pr, pg, pb);
                if (_orbBrush == null && _ambientOrb != null) { _orbBrush = new SolidColorBrush(pausedOrbCol); _ambientOrb.Background = _orbBrush; }
                else if (_orbBrush != null && !_orbBrush.IsFrozen) _orbBrush.Color = pausedOrbCol;
                _dispR = pr; _dispG = pg; _dispB = pb;
                _lastUiR = pr; _lastUiG = pg; _lastUiB = pb; _lastUiAlpha = pa;
                if (!hc) ApplyLiveGlowColors(pr, pg, pb, true);
            }
        }

        private void OnEngineFrame()
        {
            if (_uiFrameAction == null)
            {
                _uiFrameAction = delegate
                {
                    UpdatePlayState();
                    if (!_engine.IsRunning) return;
                    if (!string.IsNullOrEmpty(_engine.HardwareWarning)) { _metaText.Text = _engine.HardwareWarning; return; }
                    if (_engine.IsSleeping) { _metaText.Text = "WMI · Idle Sleep"; return; }
                    if (_engine.IsDimmed) { _metaText.Text = string.Format("WMI · Idle Dim (20%) · #{0:X2}{1:X2}{2:X2}", _engine.TargetR, _engine.TargetG, _engine.TargetB); return; }
                    string extra = (_engine.ModeIndex == 8) ? string.Format(" · {0:0}°C", _engine.CachedTemp) : "";
                    _metaText.Text = string.Format("WMI · 1-Zone RGB · #{0:X2}{1:X2}{2:X2}{3}", _engine.TargetR, _engine.TargetG, _engine.TargetB, extra);
                };
            }
            Dispatcher.BeginInvoke(_uiFrameAction);
        }

        private void OnUiRenderFrame(object sender, EventArgs e)
        {
            if (!_engine.IsRunning) return;
            if (_playerEdgeGlow != null && _playerEdgeGlow.Visibility == Visibility.Visible && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
            {
                double tGlow = _renderClock.ElapsedMilliseconds / 1000.0;
                _playerEdgeGlow.Opacity = 0.56 + 0.14 * Math.Sin(tGlow * 1.35);
            }
            if (SystemParameters.ClientAreaAnimation)
            {
                long now = _renderClock.ElapsedMilliseconds;
                double dt = Math.Min(0.05, Math.Max(0.001, (now - _lastRenderMs) / 1000.0));
                _lastRenderMs = now;

                double alpha = 1.0 - Math.Exp(-dt * 16.0);
                _dispR += (_engine.TargetR - _dispR) * alpha;
                _dispG += (_engine.TargetG - _dispG) * alpha;
                _dispB += (_engine.TargetB - _dispB) * alpha;
            }
            else
            {
                _dispR = _engine.TargetR;
                _dispG = _engine.TargetG;
                _dispB = _engine.TargetB;
            }

            byte r = (byte)Math.Max(0, Math.Min(255, Math.Round(_dispR)));
            byte g = (byte)Math.Max(0, Math.Min(255, Math.Round(_dispG)));
            byte b = (byte)Math.Max(0, Math.Min(255, Math.Round(_dispB)));

            bool highContrast = SystemParameters.HighContrast;
            double intensity = Math.Max(r, Math.Max(g, b)) / 255.0;
            byte orbAlpha = highContrast ? (byte)255 : (byte)Math.Round(22 + 168 * Math.Pow(intensity, 1.35));
            if (r == _lastUiR && g == _lastUiG && b == _lastUiB && orbAlpha == _lastUiAlpha) return;
            _lastUiR = r; _lastUiG = g; _lastUiB = b; _lastUiAlpha = orbAlpha;
            _lastActiveR = r; _lastActiveG = g; _lastActiveB = b; _lastActiveOrbAlpha = orbAlpha; _hasActiveColor = true;

            if (_orbLensImage != null && !highContrast && _viewPlayer != null && _viewPlayer.Visibility == Visibility.Visible)
                _orbLensImage.Opacity = Math.Max(0.0, 0.85 * (1.0 - Math.Pow(intensity, 1.2)));
            var orbColor = MediaColor.FromArgb(orbAlpha, r, g, b);
            if (_orbBrush == null) { _orbBrush = new SolidColorBrush(orbColor); _ambientOrb.Background = _orbBrush; }
            else _orbBrush.Color = orbColor;
            if (!highContrast)
            {
                ApplyLiveGlowColors(r, g, b, _engine.IsRunning && !_engine.IsSleeping);

                // Adaptive 0.5 perceived luminance flip on live-tinted controls
                double effLuma = ((0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0) * (orbAlpha / 255.0);
                bool invert = effLuma > 0.50;
                if (invert != _lastBrightInvert && _fgDark != null && _fgLight != null)
                {
                    _lastBrightInvert = invert;
                    var fg = invert ? _fgDark : _fgLight;
                    if (_btnPlayPause != null) _btnPlayPause.Foreground = fg;
                    if (_btnPrev != null) _btnPrev.Foreground = fg;
                    if (_btnNext != null) _btnNext.Foreground = fg;
                }
            }
        }

        private void ApplyLiveGlowColors(byte r, byte g, byte b, bool isActive)
        {
            if (SystemParameters.HighContrast) return;
            const byte bgR = 38, bgG = 40, bgB = 46;
            const byte bgRimR = 92, bgRimG = 96, bgB_Rim = 108;

            double rawMax = Math.Max(r, Math.Max(g, b)) / 255.0;
            // Normalize RGB to its hue so tiles/cards keep a constant calm average glow regardless of 100% brightness
            double hScale = (rawMax > 0.04) ? (1.0 / rawMax) : 0.0;
            byte hR = (byte)(rawMax > 0.04 ? Math.Min(255, Math.Round(r * hScale)) : bgR);
            byte hG = (byte)(rawMax > 0.04 ? Math.Min(255, Math.Round(g * hScale)) : bgG);
            byte hB = (byte)(rawMax > 0.04 ? Math.Min(255, Math.Round(b * hScale)) : bgB);

            const double avgTileMix = 0.48;
            // Exact VictusRgbStudio_15fb reference math for main player buttons (raw orb RGB, exact activeMix curve).
            double iconMix = isActive ? Math.Min(1.0, Math.Max(r, Math.Max(g, b)) / 255.0) : 0.0;
            byte eR = (byte)Math.Round(bgR + (r - bgR) * iconMix);
            byte eG = (byte)Math.Round(bgG + (g - bgG) * iconMix);
            byte eB = (byte)Math.Round(bgB + (b - bgB) * iconMix);

            byte rTint = (byte)Math.Min(255, Math.Round(bgRimR + (Math.Min(255, r * 0.65 + 85) - bgRimR) * iconMix));
            byte gTint = (byte)Math.Min(255, Math.Round(bgRimG + (Math.Min(255, g * 0.65 + 85) - bgRimG) * iconMix));
            byte bTint = (byte)Math.Min(255, Math.Round(bgB_Rim + (Math.Min(255, b * 0.65 + 85) - bgB_Rim) * iconMix));

            // Constant calm average glow for large tiles/SoftPanel cards when active; neutral charcoal when paused
            double tileMix = isActive ? avgTileMix : 0.0;
            byte tR = (byte)Math.Round(bgR + (hR - bgR) * tileMix);
            byte tG = (byte)Math.Round(bgG + (hG - bgG) * tileMix);
            byte tB = (byte)Math.Round(bgB + (hB - bgB) * tileMix);

            byte trTint = (byte)Math.Min(255, Math.Round(bgRimR + (Math.Min(255, hR * 0.60 + 82) - bgRimR) * tileMix));
            byte tgTint = (byte)Math.Min(255, Math.Round(bgRimG + (Math.Min(255, hG * 0.60 + 82) - bgRimG) * tileMix));
            byte tbTint = (byte)Math.Min(255, Math.Round(bgB_Rim + (Math.Min(255, hB * 0.60 + 82) - bgB_Rim) * tileMix));

            // Exact VictusRgbStudio_15fb reference alphas (layered Liquid Glass orbs with specular depth)
            byte rimAlpha = (byte)Math.Round(95 + 120 * iconMix);
            byte bgAlpha = (byte)Math.Round(48 + 72 * iconMix);
            byte transRimAlpha = (byte)Math.Round(110 + 135 * iconMix);
            byte transBgAlpha = (byte)Math.Round(54 + 82 * iconMix);

            if (_orbGlow != null && !_orbGlow.IsFrozen) _orbGlow.Color = MediaColor.FromRgb(eR, eG, eB);
            if (_ambientStop != null && !_ambientStop.IsFrozen) _ambientStop.Color = MediaColor.FromArgb((byte)Math.Round(70 + 30 * iconMix), (byte)(eR / 2 + 16), (byte)(eG / 2 + 17), (byte)(eB / 2 + 20));
            if (_liveRimTopStop != null && !_liveRimTopStop.IsFrozen) _liveRimTopStop.Color = MediaColor.FromArgb((byte)Math.Round(105 + 60 * iconMix), rTint, gTint, bTint);
            if (_liveRimStop != null && !_liveRimStop.IsFrozen) _liveRimStop.Color = MediaColor.FromArgb(rimAlpha, eR, eG, eB);
            if (_liveBgTopStop != null && !_liveBgTopStop.IsFrozen) _liveBgTopStop.Color = MediaColor.FromArgb((byte)Math.Round(32 + 16 * iconMix), rTint, gTint, bTint);
            if (_liveBgStop != null && !_liveBgStop.IsFrozen) _liveBgStop.Color = MediaColor.FromArgb(bgAlpha, eR, eG, eB);
            if (_liveTransportRimStop != null && !_liveTransportRimStop.IsFrozen) _liveTransportRimStop.Color = MediaColor.FromArgb(transRimAlpha, rTint, gTint, bTint);
            if (_liveTransportBgStop != null && !_liveTransportBgStop.IsFrozen) _liveTransportBgStop.Color = MediaColor.FromArgb(transBgAlpha, eR, eG, eB);
            if (_livePanelRimTop != null && !_livePanelRimTop.IsFrozen) _livePanelRimTop.Color = MediaColor.FromArgb((byte)Math.Round(38 + 42 * tileMix), trTint, tgTint, tbTint);
            if (_livePanelRimBot != null && !_livePanelRimBot.IsFrozen) _livePanelRimBot.Color = MediaColor.FromArgb((byte)Math.Round(55 + 65 * tileMix), tR, tG, tB);
            if (_liveInnerRimTop != null && !_liveInnerRimTop.IsFrozen) _liveInnerRimTop.Color = MediaColor.FromArgb((byte)Math.Round(85 + 50 * iconMix), rTint, gTint, bTint);
            if (_liveInnerRimBot != null && !_liveInnerRimBot.IsFrozen) _liveInnerRimBot.Color = MediaColor.FromArgb((byte)Math.Round(80 + 70 * iconMix), eR, eG, eB);
            if (_liveSpecTop != null && !_liveSpecTop.IsFrozen) _liveSpecTop.Color = MediaColor.FromArgb((byte)Math.Round(28 + 18 * iconMix), rTint, gTint, bTint);
            if (_liveSpecBot != null && !_liveSpecBot.IsFrozen) _liveSpecBot.Color = MediaColor.FromArgb((byte)Math.Round(30 + 24 * iconMix), eR, eG, eB);

            // Smoky dark glass center + richer visible colored contour spill along edges (keeps white text crisp!)
            if (_tileSpillMidStop != null && !_tileSpillMidStop.IsFrozen) _tileSpillMidStop.Color = MediaColor.FromArgb((byte)Math.Round(168 + 18 * tileMix), (byte)Math.Round(12 + tR * 0.36), (byte)Math.Round(15 + tG * 0.36), (byte)Math.Round(22 + tB * 0.36));
            if (_tileSpillBotStop != null && !_tileSpillBotStop.IsFrozen) _tileSpillBotStop.Color = MediaColor.FromArgb((byte)Math.Round(190 + 30 * tileMix), (byte)Math.Round(18 + hR * 0.48), (byte)Math.Round(20 + hG * 0.48), (byte)Math.Round(28 + hB * 0.48));
            if (_tileActiveMidStop != null && !_tileActiveMidStop.IsFrozen) _tileActiveMidStop.Color = MediaColor.FromArgb((byte)Math.Round(176 + 22 * tileMix), (byte)Math.Round(18 + tR * 0.54), (byte)Math.Round(20 + tG * 0.54), (byte)Math.Round(30 + tB * 0.54));
            if (_tileActiveBotStop != null && !_tileActiveBotStop.IsFrozen) _tileActiveBotStop.Color = MediaColor.FromArgb((byte)Math.Round(204 + 28 * tileMix), (byte)Math.Round(24 + hR * 0.68), (byte)Math.Round(26 + hG * 0.68), (byte)Math.Round(36 + hB * 0.68));
            if (_tileEdgeLeftStop != null && !_tileEdgeLeftStop.IsFrozen) _tileEdgeLeftStop.Color = MediaColor.FromArgb((byte)Math.Round(46 + 96 * tileMix), hR, hG, hB);
            if (_tileEdgeRightStop != null && !_tileEdgeRightStop.IsFrozen) _tileEdgeRightStop.Color = MediaColor.FromArgb((byte)Math.Round(46 + 96 * tileMix), hR, hG, hB);
            if (_tileHaloMidStop != null && !_tileHaloMidStop.IsFrozen) _tileHaloMidStop.Color = MediaColor.FromArgb((byte)Math.Round(36 + 72 * tileMix), trTint, tgTint, tbTint);
            if (_tileHaloBotStop != null && !_tileHaloBotStop.IsFrozen) _tileHaloBotStop.Color = MediaColor.FromArgb((byte)Math.Round(84 + 128 * tileMix), hR, hG, hB);
            if (_tileRimMidStop != null && !_tileRimMidStop.IsFrozen) _tileRimMidStop.Color = MediaColor.FromArgb((byte)Math.Round(52 + 88 * tileMix), hR, hG, hB);
            if (_tileRimBotStop != null && !_tileRimBotStop.IsFrozen) _tileRimBotStop.Color = MediaColor.FromArgb((byte)Math.Round(96 + 132 * tileMix), trTint, tgTint, tbTint);

            // Dock tab fills: inactive stays pure transparent glass; active simply enhances the frosted white shine (matches legacy)
            if (_tabClearBg != null && !_tabClearBg.IsFrozen)
                _tabClearBg.Color = MediaColor.FromArgb(0, 255, 255, 255);
            if (_tabActiveBg != null && !_tabActiveBg.IsFrozen)
                _tabActiveBg.Color = MediaColor.FromArgb((byte)Math.Round(36 + 22 * iconMix), 255, 255, 255);

            // Keep CurrentsGlowText static frosted pink/violet-white (like old build) so icon glyphs stay crisp & luminous;
            // keep sliders dynamically tinted with the live orb hue.
            if (_glowTextStop0 != null && !_glowTextStop0.IsFrozen) _glowTextStop0.Color = MediaColor.FromRgb(255, 184, 210);
            if (_glowTextStop1 != null && !_glowTextStop1.IsFrozen) _glowTextStop1.Color = MediaColor.FromRgb(230, 206, 255);
            if (_glowTextStop2 != null && !_glowTextStop2.IsFrozen) _glowTextStop2.Color = Colors.White;

            double accentMix = isActive ? Math.Max(0.35, iconMix) : 0.0;
            byte a0R = (byte)Math.Round(235 + (Math.Min(255, hR * 0.85 + 38) - 235) * accentMix);
            byte a0G = (byte)Math.Round(238 + (Math.Min(255, hG * 0.85 + 38) - 238) * accentMix);
            byte a0B = (byte)Math.Round(246 + (Math.Min(255, hB * 0.85 + 38) - 246) * accentMix);
            byte a1R = (byte)Math.Round(240 + (Math.Min(255, hR * 0.42 + 148) - 240) * accentMix);
            byte a1G = (byte)Math.Round(242 + (Math.Min(255, hG * 0.42 + 148) - 242) * accentMix);
            byte a1B = (byte)Math.Round(248 + (Math.Min(255, hB * 0.42 + 148) - 248) * accentMix);
            if (_sliderGradStop0 != null && !_sliderGradStop0.IsFrozen) _sliderGradStop0.Color = MediaColor.FromRgb(a0R, a0G, a0B);
            if (_sliderGradStop1 != null && !_sliderGradStop1.IsFrozen) _sliderGradStop1.Color = MediaColor.FromRgb(a1R, a1G, a1B);
            if (_sliderGradStop2 != null && !_sliderGradStop2.IsFrozen) _sliderGradStop2.Color = Colors.White;
        }

        // =========================================================
        // Fluid Spring Motion (ColorOS-inspired tactile physics)
        // =========================================================
        private void UpgradeSoftPanelsToContourGlow(DependencyObject root)
        {
            if (root == null) return;
            var softStyle = _rootShell != null ? _rootShell.TryFindResource("SoftPanel") as Style : null;
            foreach (object obj in LogicalTreeHelper.GetChildren(root))
            {
                DependencyObject child = obj as DependencyObject;
                if (child == null) continue;
                var bd = child as Border;
                if (bd != null && softStyle != null && bd.Style == softStyle && !(bd.Tag is string && (string)bd.Tag == "__contour"))
                {
                    bd.Tag = "__contour";
                    Thickness origPad = bd.Padding;
                    CornerRadius cr = bd.CornerRadius;
                    double innerR = Math.Max(4.0, cr.TopLeft - 1.0);
                    bd.Background = (System.Windows.Media.Brush)_tileBaseBrush;
                    bd.BorderBrush = (System.Windows.Media.Brush)_tileOuterRimBrush;
                    bd.BorderThickness = new Thickness(1);
                    bd.Padding = new Thickness(0);

                    UIElement innerContent = bd.Child;
                    bd.Child = null;
                    var wrap = new Grid();
                    wrap.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(innerR),
                        Background = (System.Windows.Media.Brush)_tileContourEdgeBrush,
                        Opacity = 0.58,
                        IsHitTestVisible = false
                    });
                    wrap.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(innerR),
                        Margin = new Thickness(1),
                        BorderThickness = new Thickness(1.8),
                        BorderBrush = (System.Windows.Media.Brush)_tileInnerHaloBrush,
                        Opacity = 0.68,
                        IsHitTestVisible = false
                    });
                    if (innerContent != null)
                    {
                        var fe = innerContent as FrameworkElement;
                        if (fe != null) fe.Margin = origPad;
                        wrap.Children.Add(innerContent);
                    }
                    bd.Child = wrap;
                    if (innerContent != null) UpgradeSoftPanelsToContourGlow(innerContent);
                    continue;
                }
                UpgradeSoftPanelsToContourGlow(child);
            }
        }

        private void AttachFluidMotionRecursive(DependencyObject root)
        {
            if (root == null) return;
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                if (child is Button || child is System.Windows.Controls.Primitives.ToggleButton)
                {
                    AttachFluidPress((FrameworkElement)child);
                }
                AttachFluidMotionRecursive(child);
            }
        }

        private static void AttachFluidPress(FrameworkElement el)
        {
            if (el == null || (el.Tag is string && (string)el.Tag == "__fluid")) return;
            // Preserve existing non-identity transforms (e.g., draggable Playlist rows)
            ScaleTransform sc = el.RenderTransform as ScaleTransform;
            if (sc == null)
            {
                if (el.RenderTransform != null && !(el.RenderTransform is MatrixTransform)) return;
                sc = new ScaleTransform(1.0, 1.0);
                el.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
                el.RenderTransform = sc;
            }
            if (el.Tag == null) el.Tag = "__fluid";

            el.MouseEnter += delegate
            {
                if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) return;
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var dur = new Duration(TimeSpan.FromMilliseconds(140));
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.032, dur) { EasingFunction = ease });
                sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.032, dur) { EasingFunction = ease });
            };
            el.PreviewMouseLeftButtonDown += delegate
            {
                if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) return;
                var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
                var dur = new Duration(TimeSpan.FromMilliseconds(75));
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.93, dur) { EasingFunction = ease });
                sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.93, dur) { EasingFunction = ease });
            };
            el.PreviewMouseLeftButtonUp += delegate
            {
                if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) return;
                var spring = new ElasticEase { Oscillations = 1, Springiness = 6.5, EasingMode = EasingMode.EaseOut };
                var dur = new Duration(TimeSpan.FromMilliseconds(360));
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(el.IsMouseOver ? 1.032 : 1.0, dur) { EasingFunction = spring });
                sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(el.IsMouseOver ? 1.032 : 1.0, dur) { EasingFunction = spring });
            };
            el.MouseLeave += delegate
            {
                if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) return;
                var spring = new CubicEase { EasingMode = EasingMode.EaseOut };
                var dur = new Duration(TimeSpan.FromMilliseconds(220));
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = spring });
                sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = spring });
            };
        }

        private static void AnimateViewEnter(UIElement view)
        {
            if (view == null || !SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) return;
            TranslateTransform tt = view.RenderTransform as TranslateTransform;
            if (tt == null)
            {
                tt = new TranslateTransform(0.0, 0.0);
                view.RenderTransform = tt;
            }
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = new Duration(TimeSpan.FromMilliseconds(180));
            view.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.62, 1.0, new Duration(TimeSpan.FromMilliseconds(130))) { EasingFunction = ease });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10.0, 0.0, dur) { EasingFunction = ease });
        }

        private static string FormatShuffleInterval(int secs)
        {
            if (secs < 60) return secs + "s";
            int m = secs / 60;
            int s = secs % 60;
            return s == 0 ? (m + "m") : (m + "m " + s + "s");
        }

        private void SetActiveView(Grid active)
        {
            Grid[] views = new Grid[] { _viewPlayer, _viewPlaylist, _viewCurated, _viewColors, _viewSystem, _viewBattery };
            for (int i = 0; i < views.Length; i++)
            {
                Grid v = views[i];
                if (v == null) continue;
                bool show = (v == active);
                if (show)
                {
                    v.Visibility = Visibility.Visible;
                    AnimateViewEnter(v);
                }
                else
                {
                    v.BeginAnimation(UIElement.OpacityProperty, null);
                    v.Opacity = 1.0;
                    v.Visibility = Visibility.Collapsed;
                }
            }
            if (_currentsCanvas != null) { _currentsCanvas.Clip = (active == _viewPlayer) ? _orbHoleClip : null; _currentsCanvas.Opacity = (active == _viewPlayer) ? 0.48 : 0.14; }
            if (_playerEdgeGlow != null) _playerEdgeGlow.Visibility = (active == _viewPlayer) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OpenCuratedView()
        {
            BuildCuratedRows();
            SetActiveView(_viewCurated);
        }

        private void SwitchTab(int tab)
        {
            Grid target = _viewPlayer;
            if (tab == 1) target = _viewColors;
            else if (tab == 2) target = _viewSystem;
            else if (tab == 3) target = _viewBattery;
            SetActiveView(target);
            bool hc = SystemParameters.HighContrast;
            var activeBg = hc ? System.Windows.SystemColors.HighlightBrush : (System.Windows.Media.Brush)_tabActiveBg;
            var clearBg = hc ? System.Windows.SystemColors.ControlBrush : (System.Windows.Media.Brush)_tabClearBg;
            var activeFg = hc ? System.Windows.SystemColors.HighlightTextBrush : (_currentsTextBrush ?? System.Windows.Media.Brushes.White);
            var mutedFg = hc ? System.Windows.SystemColors.ControlTextBrush : (System.Windows.Media.Brush)_tabMutedFg;
            bool onRgb = (tab == 0 || tab == 1);
            _btnTabPlayer.Background = onRgb ? activeBg : clearBg; _btnTabPlayer.Foreground = onRgb ? activeFg : mutedFg;
            _btnTabBattery.Background = (tab == 3) ? activeBg : clearBg; _btnTabBattery.Foreground = (tab == 3) ? activeFg : mutedFg;
            _btnTabSystem.Background = (tab == 2) ? activeBg : clearBg; _btnTabSystem.Foreground = (tab == 2) ? activeFg : mutedFg;
        }

        private void RefreshBatteryUi()
        {
            if (_battPctText == null) return;
            _updatingBattUi = true;
            try
            {
                _battPctText.Text = _engine.BattPercent + "%";
                _battStatusText.Text = _engine.BattStatusLabel;
                _battSubHeader.Text = "Board " + _engine.BattBoardId + " · BIOS " + _engine.BattBiosVer + " · " + (_engine.BattAcOnline ? "AC Online" : "On Battery");
                _battWattsText.Text = (_engine.BattWatts > 0 ? "+" : "") + _engine.BattWatts.ToString("0.0") + " W";
                _battVoltsText.Text = _engine.BattVolts > 0 ? _engine.BattVolts.ToString("0.00") + " V" : "-- V";
                _battHealthText.Text = _engine.BattHealthPct > 0 ? _engine.BattHealthPct.ToString("0") + "%" : "--%";
                _battFwText.Text = HpWmiController.DecodeBatteryStateByte(_engine.BattFwStateByte);
                _battDiagText.Text = "Readback: [" + _engine.BattRawHex + "] · " + _engine.BattLastLog + (RgbEngine.IsOhmanRunning() ? "\nOhman active: WMI retries enabled. Disable Ohman Lighting to avoid RGB overlap." : "");

                _chkBattLimit.IsChecked = _engine.BattLimiterEnabled;
                _chkBattBypass.IsChecked = _engine.BattBypassFull;
                _chkBattRestoreExit.IsChecked = _engine.BattRestoreAutoOnExit;
                _battStopSlider.Value = _engine.BattStopPct;
                _battStartSlider.Value = _engine.BattStartPct;
                _battOffMinSlider.Value = _engine.BattOffMinPct;
                _battStopVal.Text = _engine.BattStopPct + "%";
                _battStartVal.Text = _engine.BattStartPct + "%";
                _battOffMinVal.Text = _engine.BattOffMinPct + "%";

                Button[] offBtns = new[] { _btnOffInhibit, _btnOffHold, _btnOffKeep, _btnOffAuto };
                for (int i = 0; i < offBtns.Length; i++)
                {
                    bool sel = (_engine.BattOffMode == i);
                    offBtns[i].Background = sel
                        ? (System.Windows.Media.Brush)MakeGlassCapsuleBrush(24, 96, 72, 165)
                        : new SolidColorBrush(MediaColor.FromArgb(175, 14, 17, 24));
                    offBtns[i].BorderBrush = sel
                        ? new SolidColorBrush(MediaColor.FromArgb(190, 74, 222, 160))
                        : new SolidColorBrush(MediaColor.FromArgb(72, 255, 255, 255));
                    offBtns[i].Foreground = System.Windows.Media.Brushes.White;
                }
            }
            finally { _updatingBattUi = false; }
        }

        private void PickColor(ref DrawColor target)
        {
            var dlg = new GlassColorPicker(target, this);
            dlg.ShowDialog();
            if (dlg.Confirmed) { target = dlg.SelectedColor; RefreshColorButtons(); _engine.SaveConfig(); }
        }

        private void RefreshColorButtons()
        {
            SetSwatch(_btnCyc1, _engine.CycColor1); SetSwatch(_btnCyc2, _engine.CycColor2); SetSwatch(_btnCyc3, _engine.CycColor3);
            _btnCyc3.IsEnabled = _engine.CycUseThree; _btnCyc3.Opacity = _engine.CycUseThree ? 1.0 : 0.35;
            SetSwatch(_btnKeyCol, _engine.KeyColor);
            SetSwatch(_btnPatternLockCol, _engine.PatternLockColor);
            SetSwatch(_btnTempCool, _engine.TempCoolColor); SetSwatch(_btnTempMid, _engine.TempMidColor); SetSwatch(_btnTempHot, _engine.TempHotColor);
        }

        internal static LinearGradientBrush MakeGlassCapsuleBrush(byte r, byte g, byte b, byte alphaBase)
        {
            byte rHi = (byte)Math.Min(255, r + 30);
            byte gHi = (byte)Math.Min(255, g + 30);
            byte bHi = (byte)Math.Min(255, b + 30);
            byte rLo = (byte)(r * 0.78);
            byte gLo = (byte)(g * 0.78);
            byte bLo = (byte)(b * 0.78);
            var lg = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(1, 1) };
            lg.GradientStops.Add(new GradientStop(MediaColor.FromArgb((byte)Math.Min(255, alphaBase + 25), rHi, gHi, bHi), 0.0));
            lg.GradientStops.Add(new GradientStop(MediaColor.FromArgb(alphaBase, r, g, b), 0.52));
            lg.GradientStops.Add(new GradientStop(MediaColor.FromArgb((byte)Math.Min(255, alphaBase + 35), rLo, gLo, bLo), 1.0));
            lg.Freeze();
            return lg;
        }

        private static void SetSwatch(Button b, DrawColor c)
        {
            if (SystemParameters.HighContrast)
            {
                b.Background = new SolidColorBrush(MediaColor.FromRgb(c.R, c.G, c.B));
                b.Foreground = ((0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0) > 0.55 ? System.Windows.Media.Brushes.Black : System.Windows.Media.Brushes.White;
                return;
            }
            // Smoky dark glass pill tinted by swatch color with matching luminous border (always crisp white text!)
            b.Background = MakeGlassCapsuleBrush((byte)(14 + c.R * 0.28), (byte)(16 + c.G * 0.28), (byte)(22 + c.B * 0.28), 186);
            b.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(195, c.R, c.G, c.B));
            b.Foreground = System.Windows.Media.Brushes.White;
        }

        private void OnTestClick(object sender, RoutedEventArgs e)
        {
            if (!_engine.Wmi.Connect()) { _metaText.Text = "WMI Error · " + _engine.Wmi.LastError; return; }
            uint rcT, rcTab;
            int ktype = _engine.Wmi.GetKeyboardType(out rcT);
            byte[] tab = _engine.Wmi.ReadColorTable(out rcTab);
            if (tab != null && tab.Length >= 28 && rcTab == 0)
            {
                _engine.OriginalTable = tab;
                _metaText.Text = string.Format("WMI OK · Type {0} · Current #{1:X2}{2:X2}{3:X2}", ktype, tab[25], tab[26], tab[27]);
            }
            else if (ktype == 3) _metaText.Text = "Per-key USB RGB (not WMI)"; else _metaText.Text = "WMI Type " + ktype + " · rc=" + rcTab;
        }

        private static object ComGet(object obj, string prop)
        {
            return obj.GetType().InvokeMember(prop, BindingFlags.GetProperty, null, obj, null);
        }

        private static void ComSet(object obj, string prop, object value)
        {
            obj.GetType().InvokeMember(prop, BindingFlags.SetProperty, null, obj, new object[] { value });
        }

        private static object ComCall(object obj, string method, params object[] args)
        {
            return obj.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, obj, args);
        }

        private static void ComRelease(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try { Marshal.ReleaseComObject(obj); } catch { }
            }
        }

        private static object ConnectTaskSchedulerRoot(out object service)
        {
            service = null;
            Type tsType = Type.GetTypeFromProgID("Schedule.Service");
            if (tsType == null) return null;
            service = Activator.CreateInstance(tsType);
            ComCall(service, "Connect");
            return ComCall(service, "GetFolder", "\\");
        }

        private static bool IsStartupTaskInstalled()
        {
            object service = null, root = null, task = null;
            try
            {
                root = ConnectTaskSchedulerRoot(out service);
                if (root == null) return false;
                task = ComCall(root, "GetTask", RgbEngine.TaskName);
                return task != null;
            }
            catch { return false; }
            finally
            {
                ComRelease(task);
                ComRelease(root);
                ComRelease(service);
            }
        }

        private static bool UnregisterStartupTask(out string err)
        {
            err = null;
            object service = null, root = null;
            try
            {
                root = ConnectTaskSchedulerRoot(out service);
                if (root == null) { err = "Task Scheduler COM unavailable"; return false; }
                ComCall(root, "DeleteTask", RgbEngine.TaskName, 0);
                return true;
            }
            catch (Exception ex)
            {
                err = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                return false;
            }
            finally
            {
                ComRelease(root);
                ComRelease(service);
            }
        }

        private static bool RegisterStartupTask(string exePath, out string err)
        {
            err = null;
            object service = null, root = null, taskDef = null;
            object triggers = null, trigger = null, settings = null;
            object principal = null, actions = null, action = null, registered = null;
            try
            {
                root = ConnectTaskSchedulerRoot(out service);
                if (root == null) { err = "Task Scheduler COM unavailable"; return false; }

                taskDef = ComCall(service, "NewTask", 0);

                triggers = ComGet(taskDef, "Triggers");
                trigger = ComCall(triggers, "Create", 9); // TASK_TRIGGER_LOGON
                ComSet(trigger, "Delay", "PT15S");

                settings = ComGet(taskDef, "Settings");
                ComSet(settings, "DisallowStartIfOnBatteries", false);
                ComSet(settings, "StopIfGoingOnBatteries", false);
                ComSet(settings, "ExecutionTimeLimit", "PT0S");

                string user = WindowsIdentity.GetCurrent().Name;
                principal = ComGet(taskDef, "Principal");
                ComSet(principal, "UserId", user);
                ComSet(principal, "LogonType", 3); // TASK_LOGON_INTERACTIVE_TOKEN
                ComSet(principal, "RunLevel", 1);  // TASK_RUNLEVEL_HIGHEST

                actions = ComGet(taskDef, "Actions");
                action = ComCall(actions, "Create", 0); // TASK_ACTION_EXEC
                ComSet(action, "Path", exePath);
                ComSet(action, "Arguments", "-autostart -minimized");
                string workDir = System.IO.Path.GetDirectoryName(exePath);
                if (!string.IsNullOrEmpty(workDir)) ComSet(action, "WorkingDirectory", workDir);

                // TASK_CREATE_OR_UPDATE = 6, TASK_LOGON_INTERACTIVE_TOKEN = 3
                registered = ComCall(root, "RegisterTaskDefinition", RgbEngine.TaskName, taskDef, 6, user, null, 3, Type.Missing);
                return registered != null;
            }
            catch (Exception ex)
            {
                err = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                return false;
            }
            finally
            {
                ComRelease(registered);
                ComRelease(action);
                ComRelease(actions);
                ComRelease(principal);
                ComRelease(settings);
                ComRelease(trigger);
                ComRelease(triggers);
                ComRelease(taskDef);
                ComRelease(root);
                ComRelease(service);
            }
        }

        private void RefreshStartupButton()
        {
            if (IsStartupTaskInstalled())
            {
                _btnStartup.Content = "Auto-Start Enabled (Click to Remove)";
                _btnStartup.Background = SystemParameters.HighContrast ? (System.Windows.Media.Brush)new SolidColorBrush(MediaColor.FromRgb(34, 135, 85)) : MakeGlassCapsuleBrush(20, 86, 62, 178);
                _btnStartup.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(190, 74, 222, 160));
            }
            else
            {
                _btnStartup.Content = "Enable Auto-Start at Boot (Silent Tray)";
                _btnStartup.Background = new SolidColorBrush(MediaColor.FromArgb(175, 14, 17, 24));
                _btnStartup.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(72, 255, 255, 255));
            }
        }

        private void OnStartupClick(object sender, RoutedEventArgs e)
        {
            string err;
            if (IsStartupTaskInstalled())
            {
                bool ok = UnregisterStartupTask(out err);
                _statusToast.Text = ok ? "Startup task removed." : "Startup remove error: " + err;
            }
            else
            {
                bool ok = RegisterStartupTask(_engine.ExePath, out err);
                _statusToast.Text = ok ? "Auto-start enabled for VictusUtilities.exe!" : "Startup install error: " + err;
            }
            RefreshStartupButton();
        }
    }

    public static class Program
    {
        private static readonly object _crashLock = new object();

        public static void LogCrash(string source, Exception ex)
        {
            try
            {
                string logPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "victus_utilities_crash.log");
                var sb = new StringBuilder();
                sb.AppendLine("============================================================");
                sb.AppendLine(string.Format("[{0:yyyy-MM-dd HH:mm:ss.fff}] Source: {1}", DateTime.Now, source));
                sb.AppendLine(ex != null ? ex.ToString() : "Unknown non-CLS exception");
                sb.AppendLine();
                lock (_crashLock)
                {
                    File.AppendAllText(logPath, sb.ToString(), Encoding.UTF8);
                }
            }
            catch { }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                LogCrash("AppDomain.UnhandledException (Terminating=" + e.IsTerminating + ")", e.ExceptionObject as Exception);
            };
            WinForms.Application.SetUnhandledExceptionMode(WinForms.UnhandledExceptionMode.CatchException);
            WinForms.Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                LogCrash("WinForms.ThreadException", e.Exception);
            };

            try
            {
                bool autoStart = false, minimized = false;
                foreach (string a in args)
                {
                    if (a.Equals("-autostart", StringComparison.OrdinalIgnoreCase)) autoStart = true;
                    if (a.Equals("-minimized", StringComparison.OrdinalIgnoreCase)) minimized = true;
                }

                var principal = new WindowsPrincipal(WindowsIdentity.GetCurrent());
                if (!principal.IsInRole(WindowsBuiltInRole.Administrator))
                {
                    var psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location) { Verb = "runas", Arguments = string.Join(" ", args) };
                    try { Process.Start(psi); } catch { }
                    return;
                }

                using (var engine = new RgbEngine(autoStart, minimized))
                {
                    WinForms.Application.Run();
                }
            }
            catch (Exception ex)
            {
                LogCrash("Program.Main", ex);
                throw;
            }
        }
    }
}