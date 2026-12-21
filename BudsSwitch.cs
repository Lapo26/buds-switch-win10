// BudsSwitch: conecta y suelta audifonos Bluetooth ya emparejados en Windows 10.
// Usa solo APIs publicas de Windows (Core Audio + KSPROPSETID_BtAudio).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[StructLayout(LayoutKind.Sequential)]
struct PropertyKey { public Guid Id; public int Pid; }

[StructLayout(LayoutKind.Sequential)]
struct PropVariant { public short Vt; public short R1, R2, R3; public IntPtr P1; public IntPtr P2; }

[StructLayout(LayoutKind.Sequential)]
struct KsProperty { public Guid Set; public int Id; public int Flags; }

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
class MMDeviceEnumeratorCom { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out IMMDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int Item(int index, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out int state);
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropertyStore
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetAt(int i, out PropertyKey key);
    [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
}

[ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDeviceTopology
{
    [PreserveSig] int GetConnectorCount(out int count);
    [PreserveSig] int GetConnector(int index, out IConnector connector);
}

[ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IConnector
{
    [PreserveSig] int GetConnectorType(out int type);
    [PreserveSig] int GetDataFlow(out int flow);
    [PreserveSig] int ConnectTo(IConnector other);
    [PreserveSig] int Disconnect();
    [PreserveSig] int IsConnected(out int connected);
    [PreserveSig] int GetConnectedTo(out IConnector other);
    [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IKsControl
{
    [PreserveSig] int KsProperty(ref KsProperty prop, int propLen, IntPtr data, int dataLen, out int returned);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioMeterInformation
{
    [PreserveSig] int GetPeakValue(out float peak);
}

class Endpoint
{
    public string Name;
    public int State;      // 1 = activo, 8 = desenchufado
    public string FilterId;
}

static class Audio
{
    const int ClsCtxAll = 23;
    static readonly Guid BtAudio = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");

    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref PropVariant v);

    static IMMDeviceEnumerator NewEnumerator() { return (IMMDeviceEnumerator)new MMDeviceEnumeratorCom(); }

    static string NameOf(IMMDevice d)
    {
        IPropertyStore store;
        if (d.OpenPropertyStore(0, out store) != 0) return "";
        PropertyKey key = new PropertyKey { Id = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = 14 };
        PropVariant v;
        if (store.GetValue(ref key, out v) != 0) return "";
        string s = v.Vt == 31 ? Marshal.PtrToStringUni(v.P1) : "";
        PropVariantClear(ref v);
        return s ?? "";
    }

    static string FilterOf(IMMDevice d)
    {
        Guid iid = typeof(IDeviceTopology).GUID;
        object o;
        if (d.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out o) != 0) return null;
        IConnector c;
        if (((IDeviceTopology)o).GetConnector(0, out c) != 0) return null;
        string id;
        return c.GetDeviceIdConnectedTo(out id) == 0 ? id : null;
    }

    // Salidas y microfonos cuyo nombre contiene el filtro, conectados o no.
    public static List<Endpoint> Find(string filter)
    {
        List<Endpoint> list = new List<Endpoint>();
        IMMDeviceCollection all;
        Marshal.ThrowExceptionForHR(NewEnumerator().EnumAudioEndpoints(2, 1 | 2 | 8, out all));
        int n;
        all.GetCount(out n);
        for (int i = 0; i < n; i++)
        {
            IMMDevice d;
            if (all.Item(i, out d) != 0) continue;
            string name = NameOf(d);
            if (name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
            int state;
            d.GetState(out state);
            list.Add(new Endpoint { Name = name, State = state, FilterId = FilterOf(d) });
        }
        return list;
    }

    public static bool IsConnected(string filter)
    {
        foreach (Endpoint e in Find(filter)) if (e.State == 1) return true;
        return false;
    }

    // Devuelve un registro legible de lo que respondio Windows.
    public static string Send(string filter, bool connect)
    {
        string log = "";
        HashSet<string> done = new HashSet<string>();
        foreach (Endpoint e in Find(filter))
        {
            if (e.FilterId == null || !done.Add(e.FilterId)) continue;
            IMMDevice d;
            int hr = NewEnumerator().GetDevice(e.FilterId, out d);
            if (hr == 0)
            {
                Guid iid = typeof(IKsControl).GUID;
                object o;
                hr = d.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out o);
                if (hr == 0)
                {
                    KsProperty p = new KsProperty { Set = BtAudio, Id = connect ? 0 : 1, Flags = 1 };
                    int ret;
                    hr = ((IKsControl)o).KsProperty(ref p, Marshal.SizeOf(p), IntPtr.Zero, 0, out ret);
                }
            }
            log += e.Name + ": 0x" + hr.ToString("X8") + Environment.NewLine;
        }
        return log;
    }

    public static float Peak()
    {
        IMMDevice d;
        if (NewEnumerator().GetDefaultAudioEndpoint(0, 1, out d) != 0) return 0;
        Guid iid = typeof(IAudioMeterInformation).GUID;
        object o;
        if (d.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out o) != 0) return 0;
        float peak;
        return ((IAudioMeterInformation)o).GetPeakValue(out peak) == 0 ? peak : 0;
    }
}

class BthEndPoint : EndPoint
{
    readonly ulong address; readonly Guid service;
    public BthEndPoint(ulong address, Guid service) { this.address = address; this.service = service; }
    public override AddressFamily AddressFamily { get { return (AddressFamily)32; } }
    public override EndPoint Create(SocketAddress a) { return this; }
    public override SocketAddress Serialize()
    {
        SocketAddress a = new SocketAddress((AddressFamily)32, 30);
        byte[] b = BitConverter.GetBytes(address);
        for (int i = 0; i < 8; i++) a[2 + i] = b[i];
        b = service.ToByteArray();
        for (int i = 0; i < 16; i++) a[10 + i] = b[i];
        for (int i = 26; i < 30; i++) a[i] = 0;
        return a;
    }
}

// Canal de los Buds donde se activa la doble conexion. La marca se pierde cuando los Buds se
// apagan en el estuche, por eso se escribe en cada conexion.
// Protocolo documentado por id6917824/galaxy-buds-multipoint y timschneeb/GalaxyBudsClient.
class BudsLink
{
    static readonly Guid Service = new Guid("f8620674-a1ed-41ab-a8b9-de9ad655729d");
    static readonly byte[] SetFlag = { 0xFC, 0x0B, 0, 1, 0x43, 4, 3, 4, 0, 0, 0x0B, 2, 0x1E, 0xAF, 0xCC };
    static readonly byte[] Query = { 0xFC, 6, 0, 1, 0x44, 0, 2, 0x9B, 0x97, 0xCC };

    readonly string filter;
    volatile bool wanted, stop;
    public volatile int Devices, Flag, Left, Right; // 0 = todavia no informado
    public volatile string Error;

    public BudsLink(string filter)
    {
        this.filter = filter;
        Thread t = new Thread(Run);
        t.IsBackground = true;
        t.Start();
    }

    // Solo debe pedirse con los Buds ya conectados: abrir el canal los llamaria.
    public void Want(bool on) { wanted = on; }
    public void Stop() { stop = true; wanted = false; }

    static List<ulong> Addresses(string filter)
    {
        List<ulong> list = new List<ulong>();
        using (RegistryKey root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices"))
        {
            if (root == null) return list;
            foreach (string mac in root.GetSubKeyNames())
                using (RegistryKey k = root.OpenSubKey(mac))
                {
                    byte[] raw = k.GetValue("Name") as byte[];
                    string name = raw == null ? "" : System.Text.Encoding.UTF8.GetString(raw);
                    if (name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) list.Add(Convert.ToUInt64(mac, 16));
                }
        }
        return list;
    }

    void Run()
    {
        while (!stop)
        {
            if (!wanted) { Devices = Flag = Left = Right = 0; Thread.Sleep(300); continue; }
            try
            {
                List<ulong> all = Addresses(filter);
                if (all.Count == 0) Error = "no encontré la dirección de los Buds";
                foreach (ulong a in all) if (wanted) Session(a);
            }
            catch (Exception ex) { Error = ex.Message; }
            for (int i = 0; i < 10 && wanted; i++) Thread.Sleep(300);
        }
    }

    void Session(ulong address)
    {
        using (Socket s = new Socket((AddressFamily)32, SocketType.Stream, (ProtocolType)3))
        {
            try { s.Connect(new BthEndPoint(address, Service)); }
            catch (SocketException ex) { Error = ex.Message; return; }
            Error = null;
            Thread.Sleep(500);
            s.Send(SetFlag);
            s.Send(Query);
            Stopwatch sinceWrite = Stopwatch.StartNew();
            List<byte> buf = new List<byte>();
            byte[] tmp = new byte[4096];
            while (wanted)
            {
                if (s.Poll(300000, SelectMode.SelectRead))
                {
                    int n = s.Receive(tmp);
                    if (n == 0) return;
                    for (int i = 0; i < n; i++) buf.Add(tmp[i]);
                    Parse(buf);
                }
                // Si los Buds informan otro valor, se vuelve a escribir.
                if (Flag != 2 && sinceWrite.ElapsedMilliseconds > 8000) { s.Send(SetFlag); sinceWrite.Restart(); }
            }
        }
    }

    static int Crc(byte[] d, int n)
    {
        int c = 0;
        for (int k = 0; k < n; k++)
        {
            c ^= d[k] << 8;
            for (int i = 0; i < 8; i++) c = (c & 0x8000) != 0 ? ((c << 1) ^ 0x1021) & 0xFFFF : (c << 1) & 0xFFFF;
        }
        return c;
    }

    void Parse(List<byte> buf)
    {
        while (buf.Count >= 4)
        {
            int len = (buf[1] | buf[2] << 8) & 0x3FF;
            bool fragment = (buf[2] & 0x20) != 0;
            if (buf[0] != 0xFC || len < 4) { buf.RemoveAt(0); continue; }
            if (buf.Count < len + 4) return;
            byte[] b = buf.GetRange(3, len).ToArray();
            if (buf[len + 3] != 0xCC || Crc(b, len - 2) != (b[len - 2] | b[len - 1] << 8)) { buf.RemoveAt(0); continue; }
            buf.RemoveRange(0, len + 4);
            if (fragment || b[0] != 1) continue;
            int end = len - 2;
            if (b[1] == 0x45 && end > 9 && b[2] == 2 && b[3] == 5) { Flag = b[8]; continue; }
            int p = b[1] == 0x45 ? 2 : b[1] == 0x44 ? 4 : end;
            for (; p + 3 < end; p += 3 + b[p + 2])
            {
                if (b[p + 2] != 1) continue;
                int id = b[p] | b[p + 1] << 8, v = b[p + 3];
                if (id == 0x021F) Devices = v;
                else if (id == 0x0208 && v <= 100) Left = v;
                else if (id == 0x0209 && v <= 100) Right = v;
            }
        }
    }
}

static class Theme
{
    public static readonly bool Dark = IsDark();
    public static readonly Color Back = Dark ? Color.FromArgb(32, 32, 36) : Color.FromArgb(250, 250, 252);
    public static readonly Color Border = Dark ? Color.FromArgb(62, 62, 68) : Color.FromArgb(214, 214, 220);
    public static readonly Color Text = Dark ? Color.FromArgb(244, 244, 246) : Color.FromArgb(28, 28, 32);
    public static readonly Color Dim = Dark ? Color.FromArgb(160, 160, 168) : Color.FromArgb(98, 98, 106);
    public static readonly Color Track = Dark ? Color.FromArgb(58, 58, 64) : Color.FromArgb(224, 224, 230);
    public static readonly Color Accent = Dark ? Color.FromArgb(96, 156, 255) : Color.FromArgb(28, 100, 226);
    public static readonly Color OnAccent = Dark ? Color.FromArgb(12, 22, 44) : Color.White;
    public static readonly Color Good = Dark ? Color.FromArgb(74, 208, 132) : Color.FromArgb(18, 140, 76);
    public static readonly Color Low = Dark ? Color.FromArgb(255, 112, 104) : Color.FromArgb(200, 42, 36);

    static bool IsDark()
    {
        object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        return v is int && (int)v == 0;
    }

    public static GraphicsPath Round(RectangleF r, float d)
    {
        GraphicsPath p = new GraphicsPath();
        d = Math.Max(1, Math.Min(d, Math.Min(r.Width, r.Height)));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // Dos auriculares dibujados en una cuadricula de 32 x 32.
    public static void DrawBuds(Graphics g, float x, float y, float size, Color c)
    {
        GraphicsState st = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(x, y);
        g.ScaleTransform(size / 32f, size / 32f);
        using (SolidBrush b = new SolidBrush(c))
        using (Pen p = new Pen(c, 5))
        {
            p.StartCap = p.EndCap = LineCap.Round;
            g.FillEllipse(b, 2, 4, 12, 12);
            g.DrawLine(p, 11.5f, 10, 11.5f, 25);
            g.FillEllipse(b, 18, 4, 12, 12);
            g.DrawLine(p, 20.5f, 10, 20.5f, 25);
        }
        g.Restore(st);
    }

    public static Bitmap Picture(int size, Color c)
    {
        Bitmap b = new Bitmap(size, size);
        using (Graphics g = Graphics.FromImage(b)) DrawBuds(g, 0, size * 0.04f, size, c);
        return b;
    }

    // Icono .ico con una imagen PNG, para incrustarlo en el ejecutable.
    public static void SaveIcon(string path)
    {
        using (Bitmap b = Picture(64, Color.FromArgb(64, 132, 246)))
        using (MemoryStream png = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(File.Create(path)))
        {
            b.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            w.Write((short)0); w.Write((short)1); w.Write((short)1);
            w.Write((byte)64); w.Write((byte)64); w.Write((short)0);
            w.Write((short)1); w.Write((short)32); w.Write((int)png.Length); w.Write(22);
            w.Write(png.ToArray());
        }
    }
}

class PillButton : Button
{
    public bool Primary = true, Quiet;
    bool hover;
    public PillButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color fill = Quiet ? (hover ? Theme.Track : Theme.Back) : Primary && Enabled ? Theme.Accent : Theme.Track;
        if (hover && Enabled && !Quiet) fill = ControlPaint.Light(fill, 0.15f);
        Color text = !Enabled || Quiet ? Theme.Dim : Primary ? Theme.OnAccent : Theme.Text;
        using (GraphicsPath p = Theme.Round(new RectangleF(1, 1, Width - 3, Height - 3), Height))
        using (SolidBrush b = new SolidBrush(fill))
        {
            g.FillPath(b, p);
            if (Focused && ShowFocusCues) using (Pen pen = new Pen(Theme.Text, 1.5f)) g.DrawPath(pen, p);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

class Switch : CheckBox
{
    public Switch() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); AutoSize = false; }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float h = Height * 0.56f, w = h * 1.85f, x = Width - w - 2, y = (Height - h) / 2, m = h * 0.18f;
        using (GraphicsPath p = Theme.Round(new RectangleF(x, y, w, h), h))
        using (SolidBrush b = new SolidBrush(Checked ? Theme.Accent : Theme.Track))
        using (SolidBrush k = new SolidBrush(Checked ? Theme.OnAccent : Theme.Dim))
        {
            g.FillPath(b, p);
            g.FillEllipse(k, Checked ? x + w - h + m : x + m, y + m, h - 2 * m, h - 2 * m);
            if (Focused && ShowFocusCues) using (Pen pen = new Pen(Theme.Text, 1.5f)) g.DrawPath(pen, p);
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, (int)x - 4, Height), Theme.Dim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

class MainForm : Form
{
    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr h, int id, int mod, int vk);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr h, int id);

    const int PlaySeconds = 2; // sonido seguido antes de conectar

    readonly string filter;
    readonly float scale;
    readonly BudsLink link;
    readonly PillButton action = new PillButton();
    readonly PillButton hide = new PillButton();
    readonly Switch auto = new Switch();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ToolTip tips = new ToolTip();
    readonly Font titleFont, smallFont, tinyFont;
    readonly Icon trayOn, trayOff;
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    string state = "";
    Color dot = Theme.Dim;
    bool connected, busy, exiting, waitForSilence;
    readonly System.Windows.Forms.Timer waiting = new System.Windows.Forms.Timer();
    bool target;
    int playing, silent, left, right, waited;

    bool startHidden;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string SettingsFile = Path.Combine(Application.StartupPath, "BudsSwitch.ini");
    static string RunCommand { get { return "\"" + Application.ExecutablePath + "\" --tray"; } }

    static bool StartsWithWindows
    {
        get
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && string.Equals(k.GetValue("BudsSwitch") as string, RunCommand, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (value) k.SetValue("BudsSwitch", RunCommand); else k.DeleteValue("BudsSwitch", false);
        }
    }

    static bool SavedAuto
    {
        get { try { return File.Exists(SettingsFile) && File.ReadAllText(SettingsFile).Trim() == "auto=1"; } catch (IOException) { return false; } }
        set
        {
            try { File.WriteAllText(SettingsFile, value ? "auto=1" : "auto=0"); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // Al iniciar con Windows queda solo el icono junto al reloj.
    protected override void SetVisibleCore(bool value)
    {
        if (startHidden) { startHidden = false; if (!IsHandleCreated) CreateHandle(); value = false; }
        base.SetVisibleCore(value);
    }

    int S(float v) { return (int)Math.Round(v * scale); }

    public MainForm(string filter, bool startHidden)
    {
        this.startHidden = startHidden;
        this.filter = filter;
        link = new BudsLink(filter);
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
        titleFont = new Font("Segoe UI Semibold", 14 * scale, GraphicsUnit.Pixel);
        smallFont = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel);
        tinyFont = new Font("Segoe UI", 11 * scale, GraphicsUnit.Pixel);
        using (Bitmap a = Theme.Picture(32, Color.FromArgb(74, 208, 132))) trayOn = Icon.FromHandle(a.GetHicon());
        using (Bitmap b = Theme.Picture(32, Color.FromArgb(150, 150, 158))) trayOff = Icon.FromHandle(b.GetHicon());

        Text = "Buds Switch";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        BackColor = Theme.Back;
        Icon = trayOn;
        ClientSize = new Size(S(236), S(118));
        using (GraphicsPath p = Theme.Round(new RectangleF(0, 0, Width, Height), S(18))) Region = new Region(p);
        StartPosition = FormStartPosition.Manual;
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(wa.Right - Width - S(12), wa.Bottom - Height - S(12));

        action.Font = smallFont;
        action.SetBounds(S(12), S(80), S(122), S(28));
        action.Click += delegate { Manual(!connected); };
        tips.SetToolTip(action, "Atajo: Ctrl+Alt+B");
        auto.Text = "Auto";
        auto.Font = smallFont;
        auto.SetBounds(S(144), S(80), S(80), S(28));
        auto.Checked = SavedAuto;
        auto.CheckedChanged += delegate { playing = silent = 0; waitForSilence = false; SavedAuto = auto.Checked; };
        tips.SetToolTip(auto, "Conectar solos cuando suene algo en el PC");
        hide.Quiet = true;
        hide.Text = "×";
        hide.AccessibleName = "Ocultar";
        hide.Font = titleFont;
        hide.SetBounds(S(206), S(8), S(22), S(22));
        hide.Click += delegate { Hide(); };
        tips.SetToolTip(hide, "Ocultar junto al reloj");
        Controls.AddRange(new Control[] { action, auto, hide });

        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add("Mostrar", null, delegate { ShowWindow(); });
        menu.Items.Add("Traer al PC", null, delegate { Manual(true); });
        menu.Items.Add("Soltar", null, delegate { Manual(false); });
        ToolStripMenuItem startup = new ToolStripMenuItem("Iniciar con Windows");
        startup.Click += delegate { StartsWithWindows = !StartsWithWindows; };
        menu.Opening += delegate { startup.Checked = StartsWithWindows; };
        menu.Items.Add(startup);
        menu.Items.Add("Salir", null, delegate { exiting = true; Close(); });
        tray.Icon = trayOff;
        tray.Text = Text;
        tray.ContextMenuStrip = menu;
        tray.MouseClick += delegate(object o, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (Visible) Hide(); else ShowWindow();
        };
        tray.Visible = true;

        waiting.Interval = 300;
        waiting.Tick += delegate { CheckSwitch(); };
        timer.Interval = 1000;
        timer.Tick += delegate { Poll(); };
        timer.Start();
        Poll();
    }

    protected override CreateParams CreateParams
    {
        get { CreateParams c = base.CreateParams; c.ClassStyle |= 0x20000; return c; } // sombra
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S(18)))
        using (Pen pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
        Theme.DrawBuds(g, S(13), S(12), S(28), connected ? Theme.Accent : Theme.Dim);
        TextRenderer.DrawText(g, "Buds4 Pro", titleFont, new Point(S(50), S(8)), Theme.Text, TextFormatFlags.NoPadding);
        using (SolidBrush b = new SolidBrush(dot)) g.FillEllipse(b, S(51), S(33), S(7), S(7));
        TextRenderer.DrawText(g, state, tinyFont, new Rectangle(S(63), S(28), S(165), S(17)), Theme.Dim,
            TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        Battery(g, "I", left, S(14));
        Battery(g, "D", right, S(124));
    }

    void Battery(Graphics g, string side, int level, int x)
    {
        int y = S(52), h = S(18);
        TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
        TextRenderer.DrawText(g, side, tinyFont, new Rectangle(x, y, S(10), h), Theme.Dim, f);
        RectangleF bar = new RectangleF(x + S(13), y + S(7), S(48), S(5));
        using (GraphicsPath p = Theme.Round(bar, bar.Height))
        using (SolidBrush b = new SolidBrush(Theme.Track)) g.FillPath(b, p);
        if (level > 0)
        {
            RectangleF full = new RectangleF(bar.X, bar.Y, Math.Max(bar.Height, bar.Width * level / 100f), bar.Height);
            using (GraphicsPath p = Theme.Round(full, full.Height))
            using (SolidBrush b = new SolidBrush(level <= 20 ? Theme.Low : Theme.Good)) g.FillPath(b, p);
        }
        TextRenderer.DrawText(g, level > 0 ? level + "%" : "–", tinyFont, new Rectangle(x + S(66), y, S(34), h), Theme.Text, f);
    }

    void ShowWindow() { Show(); Activate(); }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterHotKey(Handle, 1, 1 | 2 | 0x4000, (int)Keys.B);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterHotKey(Handle, 1);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312) Manual(!connected);
        base.WndProc(ref m);
        if (m.Msg == 0x0084 && (int)m.Result == 1) m.Result = (IntPtr)2; // arrastrar desde cualquier parte
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
        else { timer.Stop(); waiting.Stop(); tray.Visible = false; link.Stop(); }
        base.OnFormClosing(e);
    }

    void Manual(bool on)
    {
        waitForSilence = !on; // si los soltaste a mano, no traerlos de nuevo hasta que haya silencio
        Switch(on);
    }

    void SetState(string text, Color c)
    {
        state = text;
        dot = c;
        AccessibleDescription = text;
        tray.Icon = connected ? trayOn : trayOff;
        tray.Text = "Buds Switch: " + text;
        Invalidate();
    }

    // Todo el audio se maneja desde el hilo de la ventana: Windows comparte el objeto de audio en el
    // proceso y falla (E_NOINTERFACE) si se usa desde otro hilo. Send vuelve enseguida.
    void Switch(bool on)
    {
        if (busy) return;
        busy = true;
        target = on;
        waited = 0;
        if (!on) link.Want(false);
        action.Enabled = false;
        SetState(on ? "Conectando..." : "Soltando...", Theme.Accent);
        Update();
        try { Audio.Send(filter, on); }
        catch (Exception ex) { Finish(ex.Message); return; }
        waiting.Start();
    }

    void CheckSwitch()
    {
        try
        {
            if (Audio.IsConnected(filter) == target) Finish(null);
            else if (++waited >= 40)
                Finish(target ? "No se conectaron. Sácalos del estuche y prueba otra vez." : "Windows no los soltó. Prueba otra vez.");
        }
        catch (Exception ex) { Finish(ex.Message); }
    }

    void Finish(string error)
    {
        waiting.Stop();
        busy = false;
        playing = silent = 0;
        if (error != null)
        {
            waitForSilence = true;
            tray.ShowBalloonTip(5000, Text, error, ToolTipIcon.Warning);
        }
        Poll();
    }

    void Poll()
    {
        if (busy) return;
        try
        {
            connected = Audio.IsConnected(filter);
            link.Want(connected);
            left = connected ? link.Left : 0;
            right = connected ? link.Right : 0;
            action.Text = connected ? "Soltar" : "Traer al PC";
            action.Primary = !connected;
            action.Enabled = true;
            action.Invalidate();
            if (!connected) SetState("No están en este PC", Theme.Dim);
            else if (link.Flag != 2) SetState("PC · activando doble...", Theme.Accent);
            else if (link.Devices >= 2) SetState("PC + otro dispositivo", Theme.Good);
            else SetState("PC · falta el teléfono", Theme.Accent);
            if (!auto.Checked) return;

            if (Audio.Peak() > 0.001f) { playing++; silent = 0; }
            else { silent++; playing = 0; }
            if (silent >= 5) waitForSilence = false;
            if (!connected && !waitForSilence && playing >= PlaySeconds) Switch(true);
        }
        catch (Exception ex) { SetState("Error: " + ex.Message, Theme.Low); }
    }
}

static class Program
{
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main(string[] args)
    {
        const string filter = "Buds";
        bool hidden = args.Length == 1 && args[0] == "--tray";
        if (args.Length > 0 && !hidden)
        {
            if (args[0] == "--icon") { Theme.SaveIcon(args[1]); return; }
            if (args[0] == "--link")
            {
                // --link segundos: activa la doble conexion y muestra lo que informan los Buds
                BudsLink k = new BudsLink(filter);
                k.Want(Audio.IsConnected(filter));
                for (int i = 0; i < int.Parse(args[1]); i++)
                {
                    Thread.Sleep(1000);
                    Console.WriteLine((i + 1) + "s marca=" + k.Flag + " dispositivos=" + k.Devices + " bateria=" + k.Left + "/" + k.Right + " pc=" + Audio.IsConnected(filter) + " " + k.Error);
                }
                k.Stop();
                return;
            }
            if (args[0] == "--connect" || args[0] == "--disconnect")
                Console.Write(Audio.Send(filter, args[0] == "--connect"));
            foreach (Endpoint e in Audio.Find(args[0] == "--list-all" ? "" : filter))
                Console.WriteLine("estado=" + e.State + " controlable=" + (e.FilterId != null) + " " + e.Name);
            return;
        }
        bool first;
        using (Mutex m = new Mutex(true, "BudsSwitch.Single", out first))
        {
            if (!first) { if (!hidden) MessageBox.Show("Buds Switch ya está abierto, junto al reloj."); return; }
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.Run(new MainForm(filter, hidden));
        }
    }
}
