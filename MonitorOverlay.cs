// MonitorOverlay - overlay movible y redimensionable que lee los sensores de MSI Afterburner
// y los FPS de RivaTuner Statistics Server. Compila con compilar.bat.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml.Serialization;
using Microsoft.Win32;

[assembly: AssemblyTitle("Monitor Overlay")]
[assembly: AssemblyProduct("Monitor Overlay")]
// La version vive solo aqui. La publicacion y el actualizador la leen de esta linea.
[assembly: AssemblyVersion("1.3.1.0")]
[assembly: AssemblyCompany("PhamNukz")]
[assembly: AssemblyDescription("Overlay con FPS, temperaturas y uso de CPU, GPU, VRAM y RAM")]
[assembly: AssemblyCopyright("github.com/PhamNukz/Monitor-Overlay")]

namespace MonitorOverlay
{
    // ---------- Configuracion ----------
    public class CellWidth
    {
        public string Id = ""; public int W = 0;
    }

    public class PanelConfig
    {
        public int Columns = 3;          // diseno de barras en vertical
        // casillas de la tabla, por filas; "" = vacia. Sin elementos = orden automatico segun Metrics
        public List<string> Cells = new List<string>();
        public List<CellWidth> Widths = new List<CellWidth>();   // anchos elegidos: "col0", "col1"... o el sensor en horizontal
        public int Style = 0;            // 0 = RivaTuner (letra pixelada), 1 = barras
        public int Rows = 127;           // lineas visibles del diseno RivaTuner (bits)
        public string FontName = "";     // "" = letra pixelada
        public bool FontBold = true;
        public int X = 40, Y = 40;
        public float Scale = 0;          // 0 = usar la escala de Windows
        public int Width = 210;          // ancho base (solo vertical)
        public bool Horizontal = false;
        public bool Bars = true;
        public int Opacity = 25;         // % del fondo
        public List<string> Metrics = new List<string>();
    }

    // Un perfil guarda todo lo que se ve: paneles, posicion en el juego y si esta fijo
    public class Profile
    {
        public string Name = "Principal";
        public string Game = "";         // .exe que lo activa solo; "" = solo a mano
        // al cerrar el juego: 0 = automatico (vinculado: cierra; sin vincular: oculta), 1 = cerrar, 2 = ocultar, 3 = dejar a la vista
        public int OnClose = 0;
        public bool Locked = false;
        public int GameMode = 0, OsdX = 10, OsdY = 10, OsdSize = 100;
        public List<PanelConfig> Panels = new List<PanelConfig>();
    }

    // Los campos de arriba son siempre los del perfil activo; Save() los copia a su perfil
    public class AppConfig
    {
        public string ActiveProfile = "";
        public bool OpenWithGame = false;   // espera sin panel junto al reloj hasta que se abra un juego vinculado
        public List<Profile> Profiles = new List<Profile>();
        public bool Locked = false;
        public int IntervalMs = 1000;
        // dentro del juego: 0 = automatico, 1 = siempre el panel propio, 2 = siempre RivaTuner
        public int GameMode = 0;
        public int Version = 0;
        public int OsdX = 10, OsdY = 10, OsdSize = 100;
        public List<PanelConfig> Panels = new List<PanelConfig>();

        public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonitorOverlay");
        public static string FilePath { get { return Path.Combine(Folder, "config.xml"); } }

        public static string BackupPath { get { return Path.Combine(Folder, "config-respaldo.xml"); } }

        static AppConfig ReadFile(string path)
        {
            for (int i = 0; i < 5; i++)
                try
                {
                    if (!File.Exists(path)) return null;
                    using (var s = File.OpenRead(path)) return (AppConfig)new XmlSerializer(typeof(AppConfig)).Deserialize(s);
                }
                catch (IOException) { Thread.Sleep(150); }       // ocupado por un antivirus o por la version anterior al cerrarse
                catch { return null; }                            // contenido danado
            return null;
        }

        public static AppConfig Load()
        {
            // Los perfiles no se pueden perder: si config.xml esta danado, o lo guardo una version antigua
            // que no conoce los perfiles, se recuperan de la copia de respaldo.
            AppConfig c = ReadFile(FilePath);
            if (c == null && File.Exists(FilePath))
                try { File.Copy(FilePath, Path.Combine(Folder, "config-ilegible.xml"), true); } catch { }
            if (c == null || c.Profiles.Count == 0)
            {
                AppConfig b = ReadFile(BackupPath);
                if (b != null && b.Profiles.Count > 0) c = b;
            }
            if (c == null) c = new AppConfig();
            if (c.Panels.Count == 0)
            {
                var p = new PanelConfig();
                p.Metrics.AddRange(new[] { "@fps", "@cputemp", "@cpu", "@gputemp", "@gpu", "@vram" });
                c.Panels.Add(p);
            }
            if (c.Version < 2)      // configuraciones anteriores no traian los FPS en el diseno de barras
            {
                foreach (var p in c.Panels) if (!p.Metrics.Contains("@fps")) p.Metrics.Insert(0, "@fps");
                c.Version = 2;
            }
            if (c.Version < 3)      // las barras pasan a ser 2 filas de 3
            {
                foreach (var p in c.Panels.Concat(c.Profiles.SelectMany(x => x.Panels))) if (p.Columns == 1) p.Columns = 3;
                c.Version = 3;
            }
            c.OsdSize = Math.Max(30, Math.Min(400, c.OsdSize)); c.OsdX = Math.Max(0, c.OsdX); c.OsdY = Math.Max(0, c.OsdY);
            c.IntervalMs = Math.Max(250, Math.Min(5000, c.IntervalMs));
            foreach (var x in c.Profiles) if (string.IsNullOrEmpty(x.Name)) x.Name = "Perfil";
            if (c.Profiles.Count == 0) { c.Profiles.Add(new Profile()); c.ActiveProfile = "Principal"; c.Store(); }
            else c.Use(c.Active);
            return c;
        }

        [XmlIgnore]
        public Profile Active { get { return Find(ActiveProfile) ?? Profiles[0]; } }

        public Profile Find(string name)
        {
            return Profiles.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
        }

        // campos activos -> perfil
        public void Store()
        {
            if (Profiles.Count == 0) return;
            Profile x = Active;
            x.Panels = Panels; x.Locked = Locked; x.GameMode = GameMode; x.OsdX = OsdX; x.OsdY = OsdY; x.OsdSize = OsdSize;
        }

        // perfil -> campos activos
        public void Use(Profile x)
        {
            if (x.Panels.Count == 0) x.Panels.AddRange(Panels.Select(Copy));
            ActiveProfile = x.Name;
            Panels = x.Panels; Locked = x.Locked; GameMode = x.GameMode; OsdX = x.OsdX; OsdY = x.OsdY; OsdSize = x.OsdSize;
        }

        public static PanelConfig Copy(PanelConfig p)
        {
            var c = new PanelConfig();
            c.Style = p.Style; c.Rows = p.Rows; c.FontName = p.FontName; c.FontBold = p.FontBold; c.X = p.X; c.Y = p.Y;
            c.Scale = p.Scale; c.Width = p.Width; c.Horizontal = p.Horizontal; c.Bars = p.Bars; c.Opacity = p.Opacity;
            c.Metrics.AddRange(p.Metrics);
            c.Columns = p.Columns; c.Cells.AddRange(p.Cells);
            foreach (var x in p.Widths) { var y = new CellWidth(); y.Id = x.Id; y.W = x.W; c.Widths.Add(y); }
            return c;
        }

        // el perfil nuevo parte como copia de lo que se ve ahora
        public Profile Add(string name)
        {
            Store();
            var x = new Profile();
            x.Name = name; x.Locked = Locked; x.GameMode = GameMode; x.OsdX = OsdX; x.OsdY = OsdY; x.OsdSize = OsdSize;
            x.Panels.AddRange(Panels.Select(Copy));
            Profiles.Add(x);
            return x;
        }

        public void Save()
        {
            try
            {
                Store();
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string tmp = FilePath + ".tmp";
                using (var s = File.Create(tmp)) { new XmlSerializer(typeof(AppConfig)).Serialize(s, this); s.Flush(true); }
                // primero el respaldo y despues el original: siempre queda al menos uno completo en el disco
                if (Profiles.Count > 0) File.Copy(tmp, BackupPath, true);
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
            }
            catch { }
        }
    }

    // ---------- Lectura de MSI Afterburner ----------
    public class Sensor
    {
        public string Name, LocalName, Units;
        public float Value, Min, Max;
        public uint Gpu;
        public bool Valid;
    }

    public class Snapshot
    {
        public string Error;             // null si hay datos
        public List<Sensor> Sensors = new List<Sensor>();
        public uint MainGpu = 0;
        public double VramTotalMb = 0;
        public string GpuName = "GPU", CpuName = "CPU";
        // valores ya resueltos: Afterburner primero y, si falta, lectura propia
        public Dictionary<string, double> V = new Dictionary<string, double>();
    }

    public static class Afterburner
    {
        const uint FILE_MAP_READ = 4;
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr OpenFileMapping(uint access, bool inherit, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr MapViewOfFile(IntPtr h, uint access, uint hi, uint lo, UIntPtr bytes);
        [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr p);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        static uint U32(IntPtr p, int off) { return unchecked((uint)Marshal.ReadInt32(p, off)); }
        static float F32(IntPtr p, int off)
        {
            return BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(p, off)), 0);
        }
        static string Str(IntPtr p, int off)
        {
            var b = new byte[260];
            Marshal.Copy(new IntPtr(p.ToInt64() + off), b, 0, 260);
            int n = Array.IndexOf(b, (byte)0);
            return Encoding.Default.GetString(b, 0, n < 0 ? 260 : n).Trim();
        }

        public static Snapshot Read()
        {
            var s = new Snapshot();
            IntPtr h = OpenFileMapping(FILE_MAP_READ, false, "MAHMSharedMemory");
            if (h == IntPtr.Zero)
            {
                s.Error = Marshal.GetLastWin32Error() == 5
                    ? "Sin permiso: ejecuta como admin" : "Abre MSI Afterburner";
                return s;
            }
            IntPtr v = MapViewOfFile(h, FILE_MAP_READ, 0, 0, UIntPtr.Zero);
            try { return Parse(v); }
            finally { if (v != IntPtr.Zero) UnmapViewOfFile(v); CloseHandle(h); }
        }

        public static Snapshot Parse(IntPtr v)
        {
            var s = new Snapshot();
            try
            {
                if (v == IntPtr.Zero || U32(v, 0) != 0x4D41484D) { s.Error = "Abre MSI Afterburner"; return s; }
                uint version = U32(v, 4);
                int header = (int)U32(v, 8), count = (int)U32(v, 12), size = (int)U32(v, 16);
                if (size < 1324 || count < 0 || count > 2048) { s.Error = "Actualiza MSI Afterburner"; return s; }

                for (int i = 0; i < count; i++)
                {
                    int o = header + i * size;
                    var e = new Sensor();
                    e.Name = Str(v, o);
                    e.Units = Str(v, o + 260);
                    e.LocalName = Str(v, o + 520);
                    if (e.LocalName.Length == 0) e.LocalName = e.Name;
                    e.Value = F32(v, o + 1300);
                    e.Min = F32(v, o + 1304);
                    e.Max = F32(v, o + 1308);
                    e.Gpu = U32(v, o + 1316);
                    e.Valid = !float.IsNaN(e.Value) && !float.IsInfinity(e.Value) && e.Value < 3e38f;
                    if (e.Name.Length > 0) s.Sensors.Add(e);
                }

                // Lista de GPUs: la principal es la que tiene mas VRAM (la dedicada)
                if (version >= 0x00020000 && header >= 32)
                {
                    int gpus = (int)U32(v, 24), gsize = (int)U32(v, 28);
                    if (gsize >= 1304 && gpus > 0 && gpus <= 16)
                        for (int i = 0; i < gpus; i++)
                        {
                            double mb = U32(v, header + count * size + i * gsize + 1300) / 1024.0;
                            if (mb > s.VramTotalMb)
                            {
                                s.VramTotalMb = mb; s.MainGpu = (uint)i;
                                string dev = Str(v, header + count * size + i * gsize + 520);
                                if (dev.Length > 0) s.GpuName = dev;
                            }
                        }
                }
                return s;
            }
            catch (Exception) { s.Error = "Error leyendo Afterburner"; s.Sensors.Clear(); return s; }
        }
    }

    // ---------- Lectura de RivaTuner Statistics Server ----------
    public class GameInfo
    {
        public int Pid;
        public double Fps, FrameMs;
        public string Api = "", Exe = "";
        public int W, H;
    }

    public static class Rtss
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenFileMapping(uint access, bool inherit, string name);
        [DllImport("kernel32.dll")] static extern IntPtr MapViewOfFile(IntPtr h, uint access, uint hi, uint lo, UIntPtr bytes);
        [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr p);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        static readonly string[] Apis = { "", "OpenGL", "DirectDraw", "Direct3D8", "Direct3D9", "Direct3D9Ex",
            "Direct3D10", "Direct3D11", "Direct3D12", "Direct3D12", "Vulkan" };

        public static GameInfo Read()
        {
            IntPtr h = OpenFileMapping(4, false, "RTSSSharedMemoryV2");
            if (h == IntPtr.Zero) return null;
            IntPtr v = MapViewOfFile(h, 4, 0, 0, UIntPtr.Zero);
            try { return v == IntPtr.Zero ? null : Parse(v, Environment.TickCount); }
            catch { return null; }
            finally { if (v != IntPtr.Zero) UnmapViewOfFile(v); CloseHandle(h); }
        }

        // Un juego sigue activo si RivaTuner actualizo su contador hace poco (o si lo vemos cambiar)
        static readonly Dictionary<int, int[]> seen = new Dictionary<int, int[]>();
        static bool Alive(int pid, int t1, int now)
        {
            int[] e;
            if (!seen.TryGetValue(pid, out e)) seen[pid] = e = new[] { t1, now - 60000 };
            else if (e[0] != t1) { e[0] = t1; e[1] = now; }
            return Math.Abs((long)unchecked(now - t1)) <= 3000 || unchecked(now - e[1]) <= 3000;
        }

        public static GameInfo Parse(IntPtr v, int now)
        {
            int ver = Marshal.ReadInt32(v, 4);
            if (Marshal.ReadInt32(v, 0) != 0x52545353 || ver < 0x00020000) return null;
            int size = Marshal.ReadInt32(v, 8), off = Marshal.ReadInt32(v, 12), n = Marshal.ReadInt32(v, 16);
            if (size < 284 || n < 0 || n > 4096) return null;
            int fg = ver >= 0x00020010 ? Marshal.ReadInt32(v, 68) : 0;
            GameInfo best = null; bool bestFg = false;
            for (int i = 0; i < n; i++)
            {
                int o = off + i * size, pid = Marshal.ReadInt32(v, o);
                if (pid == 0) continue;
                int t0 = Marshal.ReadInt32(v, o + 268), t1 = Marshal.ReadInt32(v, o + 272);
                int frames = Marshal.ReadInt32(v, o + 276), us = Marshal.ReadInt32(v, o + 280);
                int span = unchecked(t1 - t0);
                if (t0 == 0 || span <= 0 || frames <= 0 || !Alive(pid, t1, now)) continue;
                bool isFg = pid == fg;
                double fps = 1000.0 * frames / span;
                if (best != null && (bestFg || (!isFg && fps <= best.Fps))) continue;
                var g = new GameInfo();
                g.Pid = pid; g.Fps = fps; g.FrameMs = us / 1000.0;
                int api = Marshal.ReadInt32(v, o + 264) & 0xFFFF;
                g.Api = api < Apis.Length ? Apis[api] : "";
                if (ver >= 0x00020014 && size >= 9232) { g.W = Marshal.ReadInt32(v, o + 9224); g.H = Marshal.ReadInt32(v, o + 9228); }
                var nm = new byte[260]; Marshal.Copy(new IntPtr(v.ToInt64() + o + 4), nm, 0, 260);
                int z = Array.IndexOf(nm, (byte)0);
                string full = Encoding.Default.GetString(nm, 0, z < 0 ? 260 : z);
                g.Exe = full.Substring(full.LastIndexOfAny(new[] { '\\', '/' }) + 1);
                best = g; bestFg = isFg;
            }
            return best;
        }
    }

    // ---------- Escritura en el OSD de RivaTuner (visible en pantalla completa) ----------
    public static class Osd
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenFileMapping(uint access, bool inherit, string name);
        [DllImport("kernel32.dll")] static extern IntPtr MapViewOfFile(IntPtr h, uint access, uint hi, uint lo, UIntPtr bytes);
        [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr p);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        const string Owner = "MonitorOverlay";
        static readonly Encoding Latin = Encoding.GetEncoding(28591);
        const int ExText = 512, Buffer = 4608;   // posiciones dentro de cada espacio del OSD

        static string Color(string hex, string t) { return "<C=" + hex + ">" + t + "<C>"; }

        public static string Compose(AppConfig cfg, int rows, Snapshot s, GameInfo game, string face, bool bold)
        {
            // con una fuente propia los espacios no alinean: se usan las etiquetas de alineacion de RivaTuner
            Func<string, int, string> Fr = delegate(string t, int w) { return face == "" ? t.PadLeft(w) : "<A=-" + w + ">" + t + "<A>"; };
            Func<string, int, string> Fl = delegate(string t, int w) { return face == "" ? t.PadRight(w) : "<A=" + w + ">" + t + "<A>"; };
            Func<string, string, string> V = delegate(string k, string f) { double d; return s.V.TryGetValue(k, out d) ? d.ToString(f, CultureInfo.InvariantCulture) : "--"; };
            Func<string, string> Gb = delegate(string k) { double d; return s.V.TryGetValue(k, out d) ? (d / 1024).ToString("0.0", CultureInfo.InvariantCulture) : "--"; };
            double ramT = Metrics.RamTotalMb(), x;
            string vn = s.VramTotalMb > 0 ? Math.Round(s.VramTotalMb / 1024) + "GB VRAM" : "VRAM";
            string rn = ramT > 0 ? Math.Ceiling(ramT / 1024 / 2) * 2 + "GB RAM" : "RAM";
            int n = Math.Max(8, Math.Max(Math.Max(s.CpuName.Length, s.GpuName.Length), Math.Max(vn.Length, rn.Length)));
            int total = n + 27;
            const string val = "FAE8DC", red = "FF5268", api = "FF7086";
            Func<string, string> heat = delegate(string k) { double d; return !s.V.TryGetValue(k, out d) ? val : d >= 90 ? "FF3C3C" : d >= 80 ? "FFC154" : val; };
            var L = new List<string>();
            if ((rows & 1) != 0)
            {
                L.Add(Color("FFFFFF", "<A=" + (total - 8) + "><FR> FPS<A>" + DateTime.Now.ToString("HH:mm:ss")));
                L.Add(" ");
            }
            Func<string, string, string, string> head = delegate(string c, string name, string pct) { return Color(c, Fr(name, n)) + Color(val, Fr(pct, 4) + Fl(" %", 2)); };
            Func<string, string> hw = delegate(string k)
            {
                return Color(heat(k + "temp"), Fr(V(k + "temp", "0"), 4)) + Color(val, Fl(" \u00B0C", 3) + Fr(V(k + "w", "0"), 4) + " W");
            };
            Func<string, string> mem = delegate(string k) { return Color(val, Fr(Gb(k), 11) + Fl(" GB", 3)) + Color(red, Fr(Gb(k + "app"), 5) + " GB"); };
            if ((rows & 2) != 0) L.Add(head("2CB2B2", s.CpuName, V("cpu", "0")) + hw("cpu"));
            if ((rows & 4) != 0) L.Add(head("34C83C", s.GpuName, V("gpu", "0")) + hw("gpu"));
            if ((rows & 8) != 0) L.Add(head("34C83C", vn, s.VramTotalMb > 0 && s.V.TryGetValue("vram", out x) ? (100 * x / s.VramTotalMb).ToString("0") : "--") + mem("vram"));
            if ((rows & 16) != 0) L.Add(head("928EE8", rn, ramT > 0 && s.V.TryGetValue("ram", out x) ? (100 * x / ramT).ToString("0") : "--") + mem("ram"));
            if ((rows & 32) != 0)
            {
                string a = game == null ? "" : (game.Api + (game.W > 0 ? " " + game.W + "x" + game.H : "")).Trim();
                L.Add(Color(api, Fl(a, total - 10) + "<A=-7><FT><A> ms"));
            }
            if (s.Error != null) L.Add(Color("FFC154", s.Error));
            if ((rows & 64) != 0) L.Add(Color("FF96A5", "<OBJ=00000000>"));
            string font = face == "" ? "" : "<FNT=" + face + ",-17," + (bold ? 700 : 400) + ",1>";
            return font + "<P=" + cfg.OsdX + "," + cfg.OsdY + "><S=" + cfg.OsdSize + ">" + string.Join("\n", L.ToArray()) + "<S>";
        }

        public static bool Write(string text, bool graph, int chars) { return With(delegate(IntPtr v) { return WriteTo(v, text, graph, chars); }); }
        public static void Release() { With(delegate(IntPtr v) { return WriteTo(v, null, false, 0); }); }

        static bool With(Func<IntPtr, bool> f)
        {
            IntPtr h = OpenFileMapping(0xF001F, false, "RTSSSharedMemoryV2");
            if (h == IntPtr.Zero) return false;
            IntPtr v = MapViewOfFile(h, 0xF001F, 0, 0, UIntPtr.Zero);
            try { return v != IntPtr.Zero && f(v); }
            catch { return false; }
            finally { if (v != IntPtr.Zero) UnmapViewOfFile(v); CloseHandle(h); }
        }

        static string OwnerOf(IntPtr v, int o)
        {
            var b = new byte[256]; Marshal.Copy(new IntPtr(v.ToInt64() + o + 256), b, 0, 256);
            int n = Array.IndexOf(b, (byte)0);
            return Latin.GetString(b, 0, n < 0 ? 256 : n);
        }

        static void Put(IntPtr v, int o, string t, int max)
        {
            byte[] b = Latin.GetBytes(t);
            int n = Math.Min(b.Length, max - 1);
            Marshal.Copy(b, 0, new IntPtr(v.ToInt64() + o), n);
            Marshal.WriteByte(v, o + n, 0);
        }

        // Mismo protocolo que el ejemplo oficial del SDK de RivaTuner. text == null libera el espacio.
        public static unsafe bool WriteTo(IntPtr v, string text, bool graph, int chars)
        {
            int ver = Marshal.ReadInt32(v, 4);
            if (Marshal.ReadInt32(v, 0) != 0x52545353 || ver < 0x0002000E || ver >= 0x00030000) return false;
            int size = Marshal.ReadInt32(v, 20), off = Marshal.ReadInt32(v, 24), n = Marshal.ReadInt32(v, 28), slot = 0;
            if (size < Buffer + 262144 || n > 64) return false;
            for (int i = 1; i < n && slot == 0; i++) if (OwnerOf(v, off + i * size) == Owner) slot = off + i * size;
            if (slot == 0 && text == null) return true;
            for (int i = 1; i < n && slot == 0; i++)      // el espacio 0 es de Afterburner
                if (OwnerOf(v, off + i * size) == "") { slot = off + i * size; Put(v, slot + 256, Owner, 256); }
            if (slot == 0) return false;

            byte* b = (byte*)v.ToPointer();
            int start = Environment.TickCount;
            // bit 0 = RivaTuner esta dibujando; se espera como maximo 100 ms
            while (Interlocked.CompareExchange(ref *(int*)(b + 36), 1, 0) != 0)
            {
                if (unchecked(Environment.TickCount - start) > 100) break;
                Thread.Sleep(1);
            }
            try
            {
                if (text == null) Marshal.Copy(new byte[size], 0, new IntPtr(v.ToInt64() + slot), size);
                else
                {
                    if (graph)
                    {
                        byte* g = b + slot + Buffer;
                        *(int*)g = 0x47523030;             // 'GR00'
                        *(int*)(g + 4) = GraphSize;
                        *(int*)(g + 8) = -chars;           // ancho y alto en caracteres
                        *(int*)(g + 12) = -2;
                        *(int*)(g + 16) = 1;
                        *(int*)(g + 20) = 4;               // tiempo de cuadro
                        *(float*)(g + 24) = 0;
                        *(float*)(g + 28) = 50000;
                        *(int*)(g + 32) = 0;
                    }
                    Put(v, slot + ExText, text, 4096);
                }
            }
            finally { *(int*)(b + 36) = 0; }
            Interlocked.Increment(ref *(int*)(b + 32));
            return true;
        }
        const int GraphSize = 36;
    }

    // ---------- Lectura propia (respaldo) ----------
    static class Nvml
    {
        [StructLayout(LayoutKind.Sequential)] struct Util { public uint Gpu, Mem; }
        [StructLayout(LayoutKind.Sequential)] struct Mem { public ulong Total, Free, Used; }
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr d);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr d, int sensor, out uint t);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr d, out Util u);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr d, out Mem m);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr d, out uint mw);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetName(IntPtr d, byte[] name, uint len);
        static bool tried; static IntPtr dev;

        public static void Fill(Snapshot s)
        {
            try
            {
                if (!tried) { tried = true; if (nvmlInit_v2() != 0 || nvmlDeviceGetHandleByIndex_v2(0, out dev) != 0) dev = IntPtr.Zero; }
                if (dev == IntPtr.Zero) return;
                uint x; Util u; Mem m;
                if (!s.V.ContainsKey("gputemp") && nvmlDeviceGetTemperature(dev, 0, out x) == 0) s.V["gputemp"] = x;
                if (!s.V.ContainsKey("gpu") && nvmlDeviceGetUtilizationRates(dev, out u) == 0) s.V["gpu"] = u.Gpu;
                if (!s.V.ContainsKey("gpuw") && nvmlDeviceGetPowerUsage(dev, out x) == 0) s.V["gpuw"] = x / 1000.0;
                if (nvmlDeviceGetMemoryInfo(dev, out m) == 0)
                {
                    if (!s.V.ContainsKey("vram")) s.V["vram"] = m.Used / 1048576.0;
                    if (s.VramTotalMb <= 0) s.VramTotalMb = m.Total / 1048576.0;
                }
                if (s.GpuName == "GPU")
                {
                    var b = new byte[96];
                    if (nvmlDeviceGetName(dev, b, 96) == 0) s.GpuName = Encoding.ASCII.GetString(b, 0, Math.Max(0, Array.IndexOf(b, (byte)0)));
                }
            }
            catch { dev = IntPtr.Zero; }   // sin tarjeta NVIDIA
        }
    }

    // VRAM que usa un proceso, segun los contadores de Windows
    static class ProcessVram
    {
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string src, IntPtr user, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhGetFormattedCounterArray(IntPtr c, uint fmt, ref uint size, out uint count, IntPtr buf);

        public static double Mb(int pid)
        {
            IntPtr q = IntPtr.Zero, c, buf = IntPtr.Zero;
            try
            {
                if (PdhOpenQuery(null, IntPtr.Zero, out q) != 0) return -1;
                if (PdhAddEnglishCounter(q, "\\GPU Process Memory(pid_" + pid + "_*)\\Dedicated Usage", IntPtr.Zero, out c) != 0) return -1;
                if (PdhCollectQueryData(q) != 0) return -1;
                uint size = 0, n;
                if (PdhGetFormattedCounterArray(c, 0x400, ref size, out n, IntPtr.Zero) != 0x800007D2 || size == 0) return -1;
                buf = Marshal.AllocHGlobal((int)size);
                if (PdhGetFormattedCounterArray(c, 0x400, ref size, out n, buf) != 0) return -1;
                double total = 0;      // elemento x64: nombre(8) estado(4+4) valor(8)
                for (int i = 0; i < n; i++)
                    if (Marshal.ReadInt32(buf, i * 24 + 8) <= 1) total += Marshal.ReadInt64(buf, i * 24 + 16);
                return total / 1048576.0;
            }
            catch { return -1; }
            finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); if (q != IntPtr.Zero) PdhCloseQuery(q); }
        }
    }

    public static class Collector
    {
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        static long pIdle, pTotal;
        static string cpuName;

        public static string ShortCpu(string n)
        {
            var m = Regex.Match(n, @"Ryzen\s+(?:Threadripper\s+)?(\d)\s+(?:PRO\s+)?(\S+)");
            if (m.Success) return "R" + m.Groups[1].Value + " " + m.Groups[2].Value;
            m = Regex.Match(n, @"i[3579]-\w+");
            if (m.Success) return m.Value;
            m = Regex.Match(n, @"Ultra\s+(\d)\s+(\S+)");
            if (m.Success) return "U" + m.Groups[1].Value + " " + m.Groups[2].Value;
            return "CPU";
        }
        public static string ShortGpu(string n)
        {
            n = Regex.Replace(n, @"NVIDIA|GeForce|AMD|Radeon|Intel|\(R\)|\(TM\)|Graphics|Laptop GPU", "", RegexOptions.IgnoreCase);
            n = Regex.Replace(n, @"\s+", " ").Trim();
            return n.Length == 0 ? "GPU" : n.Length > 14 ? n.Substring(0, 14).Trim() : n;
        }

        static void FromAb(Snapshot s, string key, string pattern, bool gpu)
        {
            var hits = s.Sensors.Where(x => x.Valid && Regex.IsMatch(x.Name, pattern, RegexOptions.IgnoreCase)).ToList();
            Sensor e = (gpu ? hits.FirstOrDefault(x => x.Gpu == s.MainGpu) : null) ?? hits.FirstOrDefault();
            if (e != null) s.V[key] = e.Value;
        }

        // Con varias GPU, Afterburner numera los nombres: "GPU1 temperature", "GPU2 usage"...
        public static void Resolve(Snapshot s)
        {
            FromAb(s, "cputemp", @"^CPU temperature$", false);
            FromAb(s, "cpu", @"^CPU usage$", false);
            FromAb(s, "cpuw", @"^CPU power$", false);
            FromAb(s, "gputemp", @"^GPU\d* temperature$", true);
            FromAb(s, "gpu", @"^GPU\d* usage$", true);
            FromAb(s, "gpuw", @"^(GPU\d* )?power$", true);
            FromAb(s, "vram", @"^(GPU\d* )?memory usage$", true);
            FromAb(s, "vramapp", @"^(GPU\d* )?memory usage \\ process$", true);
            FromAb(s, "ram", @"^RAM usage$", false);
            FromAb(s, "ramapp", @"^RAM usage \\ process$", false);
        }

        static int appPid, appTick; static double appVram = -1;
        public static Snapshot Collect(int gamePid)
        {
            Snapshot s = Afterburner.Read();
            Resolve(s);
            Nvml.Fill(s);
            s.GpuName = ShortGpu(s.GpuName);

            long idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user))
            {
                long total = kernel + user, dt = total - pTotal, di = idle - pIdle;
                if (pTotal > 0 && dt > 0 && !s.V.ContainsKey("cpu")) s.V["cpu"] = Math.Max(0, 100.0 * (dt - di) / dt);
                pTotal = total; pIdle = idle;
            }
            double used = Metrics.RamUsedMb();
            if (used > 0 && !s.V.ContainsKey("ram")) s.V["ram"] = used;

            if (cpuName == null)
            {
                cpuName = "CPU";
                try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                        cpuName = ShortCpu((string)k.GetValue("ProcessorNameString"));
                }
                catch { }
            }
            s.CpuName = cpuName;

            if (gamePid != 0)
            {
                if (!s.V.ContainsKey("vramapp")) 
                {
                    // es la consulta mas cara: cada 3 segundos basta
                    if (gamePid != appPid || unchecked(Environment.TickCount - appTick) >= 2900) { appVram = ProcessVram.Mb(gamePid); appPid = gamePid; appTick = Environment.TickCount; }
                    if (appVram >= 0) s.V["vramapp"] = appVram;
                }
                if (!s.V.ContainsKey("ramapp"))
                    try { using (var p = Process.GetProcessById(gamePid)) s.V["ramapp"] = p.WorkingSet64 / 1048576.0; } catch { }
            }
            else { s.V.Remove("vramapp"); s.V.Remove("ramapp"); }
            return s;
        }
    }

    // ---------- Fuentes instaladas ----------
    public static class Fonts
    {
        public static bool Exists(string name)
        {
            try { using (var f = new FontFamily(name)) return true; } catch { return false; }
        }

        public static Font Make(string name, float size, bool bold, GraphicsUnit unit)
        {
            try
            {
                using (var f = new FontFamily(name))
                {
                    var st = bold ? FontStyle.Bold : FontStyle.Regular;
                    if (!f.IsStyleAvailable(st))    // algunas fuentes no traen todos los estilos
                        foreach (var alt in new[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic, FontStyle.Bold | FontStyle.Italic })
                            if (f.IsStyleAvailable(alt)) { st = alt; break; }
                    return new Font(name, size, st, unit);
                }
            }
            catch { return new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, unit); }
        }
    }

    public class NameBox : Form
    {
        readonly TextBox box = new TextBox();
        public string Value { get { return box.Text.Trim(); } }

        // check devuelve el problema, o null si el nombre sirve
        public NameBox(string title, string initial, Func<string, string> check)
        {
            Text = title; Font = SystemFonts.MessageBoxFont;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; TopMost = true;
            int u = Math.Max(16, Font.Height);
            ClientSize = new Size(u * 18, u * 8);
            var tip = new Label(); tip.Text = "Nombre del perfil:"; tip.AutoSize = true; tip.Location = new Point(u, u * 3 / 4);
            box.SetBounds(u, u * 2, u * 16, u * 2); box.MaxLength = 40; box.Text = initial; box.SelectAll();
            var error = new Label(); error.ForeColor = Color.Firebrick; error.AutoSize = true; error.Location = new Point(u, u * 15 / 4);
            var ok = new Button(); ok.Text = "Guardar"; ok.SetBounds(u * 6, u * 21 / 4, u * 5, u * 2);
            var no = new Button(); no.Text = "Cancelar"; no.DialogResult = DialogResult.Cancel; no.SetBounds(u * 12, u * 21 / 4, u * 5, u * 2);
            ok.Click += delegate { string e = check(Value); error.Text = e ?? ""; if (e == null) DialogResult = DialogResult.OK; };
            AcceptButton = ok; CancelButton = no;
            Controls.AddRange(new Control[] { box, tip, error, ok, no });
        }
    }

    public class FontPicker : Form
    {
        readonly ListBox list = new ListBox();
        readonly TextBox search = new TextBox();
        readonly CheckBox bold = new CheckBox();
        readonly List<string> all = new List<string>();
        const string Pixel = "(Pixelada)";
        public event Action Changed;
        public string FontFace { get { var t = list.SelectedItem as string; return t == null || t == Pixel ? "" : t; } }
        public bool Bold { get { return bold.Checked; } }

        public FontPicker(string face, bool isBold)
        {
            Text = "Elegir letra"; Font = SystemFonts.MessageBoxFont;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; TopMost = true;
            int u = Math.Max(16, Font.Height);
            ClientSize = new Size(u * 20, u * 23);
            var tip = new Label(); tip.Text = "Buscar (el cambio se ve al instante en el panel):"; tip.AutoSize = true; tip.Location = new Point(u / 2, u / 2);
            search.SetBounds(u / 2, u * 2, u * 19, u * 2);
            list.SetBounds(u / 2, u * 4, u * 19, u * 15); list.IntegralHeight = false;
            bold.Text = "Negrita"; bold.Checked = isBold; bold.SetBounds(u / 2, u * 20, u * 7, u * 2);
            var ok = new Button(); ok.Text = "Aceptar"; ok.DialogResult = DialogResult.OK; ok.SetBounds(u * 8, u * 20, u * 11 / 2, u * 2);
            var no = new Button(); no.Text = "Cancelar"; no.DialogResult = DialogResult.Cancel; no.SetBounds(u * 14, u * 20, u * 11 / 2, u * 2);
            AcceptButton = ok; CancelButton = no;
            Controls.AddRange(new Control[] { tip, search, list, bold, ok, no });
            all.Add(Pixel);
            using (var c = new InstalledFontCollection()) foreach (var f in c.Families) if (f.Name.Length > 0 && !f.Name.StartsWith("@")) all.Add(f.Name);
            list.Items.AddRange(all.ToArray());
            list.SelectedItem = face == "" ? Pixel : face;
            list.SelectedIndexChanged += delegate { if (list.SelectedIndex >= 0) Raise(); };
            bold.CheckedChanged += delegate { Raise(); };
            search.TextChanged += delegate
            {
                list.BeginUpdate(); list.Items.Clear();
                list.Items.AddRange(all.Where(x => x.IndexOf(search.Text, StringComparison.CurrentCultureIgnoreCase) >= 0).ToArray());
                list.EndUpdate();
                if (list.Items.Count > 0) list.SelectedIndex = 0;
            };
        }
        void Raise() { if (Changed != null) Changed(); }
    }

    // ---------- Letra pixelada 5x7 ----------
    public static class PixelFont
    {
        static readonly Dictionary<char, string[]> G = new Dictionary<char, string[]>();
        static PixelFont()
        {
            string[] f = {
                "0 #####/#...#/#...#/#...#/#...#/#...#/#####", "1 .##../..#../..#../..#../..#../..#../..#..",
                "2 #####/....#/....#/#####/#..../#..../#####", "3 #####/....#/....#/#####/....#/....#/#####",
                "4 #...#/#...#/#...#/#####/....#/....#/....#", "5 #####/#..../#..../#####/....#/....#/#####",
                "6 #####/#..../#..../#####/#...#/#...#/#####", "7 #####/....#/....#/....#/....#/....#/....#",
                "8 #####/#...#/#...#/#####/#...#/#...#/#####", "9 #####/#...#/#...#/#####/....#/....#/#####",
                "A #####/#...#/#...#/#####/#...#/#...#/#...#", "B ####./#...#/#...#/####./#...#/#...#/####.",
                "C #####/#..../#..../#..../#..../#..../#####", "D ####./#...#/#...#/#...#/#...#/#...#/####.",
                "E #####/#..../#..../####./#..../#..../#####", "F #####/#..../#..../####./#..../#..../#....",
                "G #####/#..../#..../#..##/#...#/#...#/#####", "H #...#/#...#/#...#/#####/#...#/#...#/#...#",
                "I .###./..#../..#../..#../..#../..#../.###.", "J ....#/....#/....#/....#/#...#/#...#/#####",
                "K #...#/#..#./#.#../##.../#.#../#..#./#...#", "L #..../#..../#..../#..../#..../#..../#####",
                "M #...#/##.##/#.#.#/#.#.#/#...#/#...#/#...#", "N #...#/##..#/##..#/#.#.#/#..##/#..##/#...#",
                "O #####/#...#/#...#/#...#/#...#/#...#/#####", "P #####/#...#/#...#/#####/#..../#..../#....",
                "Q #####/#...#/#...#/#...#/#.#.#/#..##/#####", "R #####/#...#/#...#/#####/#.#../#..#./#...#",
                "S #####/#..../#..../#####/....#/....#/#####", "T #####/..#../..#../..#../..#../..#../..#..",
                "U #...#/#...#/#...#/#...#/#...#/#...#/#####", "V #...#/#...#/#...#/#...#/#...#/.#.#./..#..",
                "W #...#/#...#/#...#/#.#.#/#.#.#/##.##/#...#", "X #...#/#...#/.#.#./..#../.#.#./#...#/#...#",
                "Y #...#/#...#/.#.#./..#../..#../..#../..#..", "Z #####/....#/...#./..#../.#.../#..../#####",
                "a ...../...../####./....#/#####/#...#/#####", "b #..../#..../#####/#...#/#...#/#...#/#####",
                "c ...../...../#####/#..../#..../#..../#####", "d ....#/....#/#####/#...#/#...#/#...#/#####",
                "e ...../...../#####/#...#/#####/#..../#####", "f ..###/..#../#####/..#../..#../..#../..#..",
                "g ...../...../#####/#...#/#####/....#/#####", "h #..../#..../#####/#...#/#...#/#...#/#...#",
                "i ..#../...../..#../..#../..#../..#../..#..", "j ...#./...../...#./...#./...#./...#./####.",
                "k #..../#..../#..#./#.#../##.../#.#../#..#.", "l .##../..#../..#../..#../..#../..#../..##.",
                "m ...../...../#####/#.#.#/#.#.#/#.#.#/#.#.#", "n ...../...../#####/#...#/#...#/#...#/#...#",
                "o ...../...../#####/#...#/#...#/#...#/#####", "p ...../...../#####/#...#/#####/#..../#....",
                "q ...../...../#####/#...#/#####/....#/....#", "r ...../...../#.###/##.../#..../#..../#....",
                "s ...../...../#####/#..../#####/....#/#####", "t ..#../..#../#####/..#../..#../..#../..###",
                "u ...../...../#...#/#...#/#...#/#...#/#####", "v ...../...../#...#/#...#/#...#/.#.#./..#..",
                "w ...../...../#.#.#/#.#.#/#.#.#/#.#.#/#####", "x ...../...../#...#/.#.#./..#../.#.#./#...#",
                "y ...../...../#...#/#...#/#####/....#/#####", "z ...../...../#####/...#./..#../.#.../#####",
                "% ##..#/##.#./...#./..#../.#.../.#.##/#..##", ". ...../...../...../...../...../.##../.##..",
                ", ...../...../...../...../..#../..#../.#...", ": ...../.##../.##../...../.##../.##../.....",
                "- ...../...../...../#####/...../...../.....", "/ ....#/....#/...#./..#../.#.../#..../#....",
                "° .###./.#.#./.###./...../...../...../.....", "( ...#./..#../.#.../.#.../.#.../..#../...#.",
                ") .#.../..#../...#./...#./...#./..#../.#...", "+ ...../..#../..#../#####/..#../..#../....." };
            foreach (string x in f) G[x[0]] = x.Substring(2).Split('/');
        }

        // Pasada 1 (outline): borde negro. Pasada 2: la letra. Todo ajustado a pixeles enteros.
        public static void Draw(Graphics g, string text, float x, float y, float pw, float ph, Color c, bool outline)
        {
            int tw = Math.Max(1, (int)Math.Round(pw)), th = Math.Max(1, (int)Math.Round(ph));
            int o = Math.Max(1, (int)Math.Round(ph * 0.65f));
            using (var b = new SolidBrush(c))
                for (int i = 0; i < text.Length; i++)
                {
                    string[] rows;
                    if (!G.TryGetValue(text[i], out rows)) continue;
                    for (int r = 0; r < 7; r++)
                    {
                        int k = 0;
                        while (k < 5)
                        {
                            if (rows[r][k] != '#') { k++; continue; }
                            int st = k; while (k < 5 && rows[r][k] == '#') k++;
                            int x0 = (int)Math.Round(x + (i * 6 + st) * pw), x1 = (int)Math.Round(x + (i * 6 + k - 1) * pw) + tw;
                            int y0 = (int)Math.Round(y + r * ph);
                            if (outline) g.FillRectangle(b, x0 - o, y0 - o, x1 - x0 + 2 * o, th + 2 * o);
                            else g.FillRectangle(b, x0, y0, x1 - x0, th);
                        }
                    }
                }
        }
    }

    // ---------- Metricas ----------
    public class Metric
    {
        public string Id, Label, Kind;
        public Metric(string id, string label, string kind) { Id = id; Label = label; Kind = kind; }
    }

    public class Reading
    {
        public string Label, Text;
        public double Fraction = -1;     // 0..1 para la barra, -1 sin barra
        public int Level = 0;            // 0 normal, 1 atencion, 2 critico
    }

    public static class Metrics
    {
        public static readonly Metric[] Known =
        {
            new Metric("@fps", "FPS", "num"),
            new Metric("@ms", "Tiempo de cuadro", "num"),
            new Metric("@cputemp", "CPU temp", "temp"),
            new Metric("@cpu", "CPU uso", "pct"),
            new Metric("@gputemp", "GPU temp", "temp"),
            new Metric("@gpu", "GPU uso", "pct"),
            new Metric("@vram", "VRAM", "vram"),
            new Metric("@ram", "RAM", "ram"),
        };

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint Length, Load;
            public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirt, AvailVirt, AvailExt;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        static double ramTotalMb = -1;
        public static double RamTotalMb()
        {
            if (ramTotalMb < 0)
            {
                var m = new MEMORYSTATUSEX();
                m.Length = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                ramTotalMb = GlobalMemoryStatusEx(ref m) ? m.TotalPhys / 1048576.0 : 0;
            }
            return ramTotalMb;
        }

        static string F(double d, string fmt) { return d.ToString(fmt, CultureInfo.CurrentCulture); }
        static double Clamp(double d) { return Math.Max(0, Math.Min(1, d)); }
        static int TempLevel(double t) { return t >= 90 ? 2 : t >= 80 ? 1 : 0; }

        public static double RamUsedMb()
        {
            var m = new MEMORYSTATUSEX();
            m.Length = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            return GlobalMemoryStatusEx(ref m) ? (m.TotalPhys - m.AvailPhys) / 1048576.0 : 0;
        }

        public static Reading Get(string id, Snapshot s, GameInfo game)
        {
            Metric m = Known.FirstOrDefault(k => k.Id == id);
            Sensor e = m != null ? null : s.Sensors.FirstOrDefault(x => x.Name == id);
            var r = new Reading();
            r.Label = m != null ? m.Label : (e != null ? e.LocalName : id);
            double v;
            if (id == "@fps" || id == "@ms")     // estos vienen de RivaTuner, no de Afterburner
            {
                r.Text = game == null ? "--" : id == "@fps" ? F(game.Fps, "0") : F(game.FrameMs, "0.0") + " ms";
                return r;
            }
            if (m != null) { if (!s.V.TryGetValue(id.Substring(1), out v)) { r.Text = "--"; return r; } }
            else if (e == null || !e.Valid) { r.Text = "--"; return r; }
            else v = e.Value;
            string kind = m != null ? m.Kind : "raw";
            if (kind == "temp") { r.Text = F(v, "0") + " °C"; r.Fraction = Clamp(v / 100); r.Level = TempLevel(v); }
            else if (kind == "pct") { r.Text = F(v, "0") + " %"; r.Fraction = Clamp(v / 100); }
            else if (kind == "vram" || kind == "ram")
            {
                double total = kind == "ram" ? RamTotalMb() : s.VramTotalMb;
                if (total > 0)
                {
                    r.Text = F(v / 1024, "0.0") + " / " + F(total / 1024, "0") + " GB";
                    r.Fraction = Clamp(v / total);
                    r.Level = r.Fraction >= 0.97 ? 2 : r.Fraction >= 0.90 ? 1 : 0;
                }
                else r.Text = F(v / 1024, "0.0") + " GB";
            }
            else if (kind == "num") r.Text = F(v, "0");
            else
            {
                bool temp = e.Units.EndsWith("C") && e.Name.ToLowerInvariant().Contains("temperature");
                r.Text = F(v, Math.Abs(v) < 10 && v != Math.Floor(v) ? "0.00" : "0") + " " + e.Units;
                if (e.Units == "%" || temp) r.Fraction = Clamp(v / 100);
                if (temp) r.Level = TempLevel(v);
            }
            return r;
        }
    }

    // ---------- Panel (ventana con transparencia por pixel) ----------
    public class Panel : Form
    {
        [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; public PT(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)] struct SZ { public int W, H; public SZ(int w, int h) { W = w; H = h; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PT pos, ref SZ size, IntPtr src, ref PT srcPos, int key, ref BLEND b, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint f);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);

        const int WS_EX_TOPMOST = 8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000;
        const float MinScale = 0.5f, MaxScale = 5f;

        public readonly PanelConfig Cfg;
        readonly App app;
        public const int MaxColumns = 12;
        const int MinCell = 50, MaxCell = 900;
        // borde derecho de cada columna (pixeles) y a que ancho guardado corresponde
        readonly List<float> edges = new List<float>(); readonly List<string> edgeIds = new List<string>(); readonly List<float> edgeW = new List<float>();
        int dragEdge = -1; string dragId = "";

        int Chosen(string id) { var x = Cfg.Widths.FirstOrDefault(y => y.Id == id); return x == null ? 0 : x.W; }

        public void SetWidth(string id, int w)
        {
            w = Math.Max(MinCell, Math.Min(MaxCell, w));
            var x = Cfg.Widths.FirstOrDefault(y => y.Id == id);
            if (x == null) { x = new CellWidth(); x.Id = id; Cfg.Widths.Add(x); }
            x.W = w;
        }

        // ---- Tabla: que sensor va en cada casilla ----
        public string[] Grid(out int ncols)
        {
            int count = Cfg.Metrics.Count;
            if (count == 0) { ncols = 0; return new string[0]; }
            if (Cfg.Cells.Count == 0)
            {
                ncols = Cfg.Horizontal ? count : Math.Min(Cfg.Columns, count);
                int f = (count + ncols - 1) / ncols;
                var auto = Enumerable.Repeat("", f * ncols).ToArray();
                // 2 columnas: una mitad en cada una. Con las demas se lee por filas, de izquierda a derecha
                for (int i = 0; i < count; i++) auto[ncols == 2 ? (i % f) * 2 + i / f : i] = Cfg.Metrics[i];
                return auto;
            }
            var cells = Cfg.Cells;         // orden a mano: se ajusta si se marcaron o quitaron sensores
            for (int i = 0; i < cells.Count; i++) if (!Cfg.Metrics.Contains(cells[i]) || cells.IndexOf(cells[i]) != i) cells[i] = "";
            if (Cfg.Horizontal) cells.RemoveAll(x => x == "");
            foreach (string id in Cfg.Metrics)
                if (!cells.Contains(id)) { int hole = cells.IndexOf(""); if (hole >= 0) cells[hole] = id; else cells.Add(id); }
            ncols = Cfg.Horizontal ? cells.Count : Cfg.Columns;
            while (cells.Count % ncols != 0) cells.Add("");
            return cells.ToArray();
        }

        // mueve una barra; si la casilla de destino esta ocupada, se intercambian
        public void MoveCell(int from, int to)
        {
            int n; string[] g = Grid(out n);
            if (from == to || from < 0 || to < 0 || from >= g.Length || to >= g.Length || g[from] == "") return;
            string t = g[from]; g[from] = g[to]; g[to] = t;
            Cfg.Cells.Clear(); Cfg.Cells.AddRange(g);
        }

        // cambia el numero de columnas conservando el orden que se ve
        public void SetTable(int columns)
        {
            int n; string[] g = Grid(out n);
            if (Cfg.Cells.Count > 0)
            {
                int f = g.Length / n;
                var order = n == 2 ? Enumerable.Range(0, g.Length).Select(i => g[(i % f) * 2 + i / f]) : g;
                var list = order.Where(x => x != "").ToList();
                Cfg.Metrics.Clear(); Cfg.Metrics.AddRange(list); Cfg.Cells.Clear();
            }
            Cfg.Columns = columns;
            Cfg.Horizontal = columns == Cfg.Metrics.Count && columns > 1;
        }

        public void AddRow()
        {
            int n; string[] g = Grid(out n);
            if (n == 0) return;
            Cfg.Horizontal = false; Cfg.Columns = n;
            Cfg.Cells.Clear(); Cfg.Cells.AddRange(g); Cfg.Cells.AddRange(Enumerable.Repeat("", n));
        }

        public bool HasEmptyRow { get { int n; string[] g = Grid(out n); for (int i = 0; i < g.Length; i += n) if (g.Skip(i).Take(n).All(x => x == "")) return true; return false; } }

        public void RemoveEmptyRows()
        {
            int n; string[] g = Grid(out n);
            Cfg.Cells.Clear();
            for (int i = 0; i < g.Length; i += n) if (g.Skip(i).Take(n).Any(x => x != "")) Cfg.Cells.AddRange(g.Skip(i).Take(n));
        }

        public int CellAt(Point p)
        {
            if (Cfg.Style != 1 || edges.Count == 0) return -1;
            int c = 0; while (c < edges.Count - 1 && p.X > edges[c]) c++;
            int f = Math.Max(0, Math.Min(gridRows - 1, (int)((p.Y - 5 * Cfg.Scale) / rowPx)));
            return f * edges.Count + c;
        }

        public bool Arranging;               // modo "mover barras" del menu
        int gridRows = 1, dragCell = -1, overCell = -1; float rowPx = 27; Point mouse;
        bool ctrl;
        // los mensajes del mouse ya dicen si Ctrl esta apretado; no hace falta mirar el teclado
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0200 || m.Msg == 0x0201) ctrl = ((long)m.WParam & 8) != 0;
            base.WndProc(ref m);
        }

        public static string TableName(int count, int columns)
        {
            int f = (count + columns - 1) / columns;
            return f + (f == 1 ? " fila de " : " filas de ") + columns;
        }

        public int EdgeAt(int x)
        {
            if (Cfg.Style != 1) return -1;
            float zone = Math.Max(5, 6 * Cfg.Scale);
            for (int i = 0; i < edges.Count; i++) if (Math.Abs(x - edges[i]) <= zone) return i;
            return -1;
        }

        enum Drag { None, Move, Scale, Width, Cell }
        Drag drag = Drag.None;
        Point startMouse, startPos;
        float startScale; int startWidth; Size startSize;
        bool hover;
        Size current = new Size(10, 10);

        public Panel(App a, PanelConfig c)
        {
            app = a; Cfg = c;
            Text = "Monitor Overlay";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            if (Cfg.Scale <= 0) using (var g = Graphics.FromHwnd(IntPtr.Zero)) Cfg.Scale = g.DpiX / 96f;
            Cfg.Scale = Math.Max(MinScale, Math.Min(MaxScale, Cfg.Scale));
            Cfg.Width = Math.Max(150, Math.Min(600, Cfg.Width));
            Cfg.Columns = Math.Max(1, Math.Min(MaxColumns, Cfg.Columns));
            EnsureOnScreen();
        }

        public void EnsureOnScreen()
        {
            var r = new Rectangle(Cfg.X, Cfg.Y, 60, 24);
            if (!Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(r)))
            {
                var b = Screen.PrimaryScreen.WorkingArea;
                Cfg.X = b.X + 40; Cfg.Y = b.Y + 40;
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                if (app != null && app.Cfg.Locked) p.ExStyle |= WS_EX_TRANSPARENT;
                return p;
            }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        public void ApplyLock()
        {
            int ex = GetWindowLong(Handle, -20);
            ex = app.Cfg.Locked ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
            SetWindowLong(Handle, -20, ex);
            hover = false;
            if (app.Cfg.Locked) Arranging = false;
            Redraw();
        }

        public void KeepOnTop()
        {
            if (Visible) SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); Redraw(); }

        // --- Dibujo ---
        static Color LevelColor(int l)
        {
            return l == 2 ? Color.FromArgb(255, 107, 107) : l == 1 ? Color.FromArgb(255, 193, 84) : Color.FromArgb(94, 214, 180);
        }

        static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Max(0.1f, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        Bitmap textCache; string textKey;

        class Cell
        {
            public string T; public int Col, Row; public Color C; public bool Right;
            public Cell(string t, int col, int row, Color c) { T = t; Col = col; Row = row; C = c; }
        }

        static float TextWidth(Graphics g, string t, Font f, StringFormat sf) { return g.MeasureString(t, f, 99999, sf).Width; }

        // Letra normal con borde negro, para leerse sobre cualquier fondo
        static void DrawOutlined(Graphics g, string t, Font f, Color c, float x, float y, float k, StringFormat sf)
        {
            using (var path = new GraphicsPath())
            {
                path.AddString(t, f.FontFamily, (int)f.Style, f.Size, new PointF(x, y), sf);
                using (var pen = new Pen(Color.FromArgb(225, 0, 0, 0), Math.Max(1.5f, 2.2f * k))) { pen.LineJoin = LineJoin.Round; g.DrawPath(pen, path); }
                using (var b = new SolidBrush(c)) g.FillPath(b, path);
            }
        }

        // Diseno tipo RivaTuner: letra pixelada en una cuadricula de caracteres
        Bitmap RenderRtss()
        {
            Snapshot s = app.Last; GameInfo game = app.GameSlow;
            float k = Cfg.Scale, pw = 2f * k, ph = 1.45f * k, cw = 6 * pw, rh = 12.5f * k, pad = 5 * k;
            var cells = new List<Cell>();
            Color white = Color.White, val = Color.FromArgb(250, 232, 220), app1 = Color.FromArgb(255, 82, 104),
                cCpu = Color.FromArgb(44, 178, 178), cGpu = Color.FromArgb(52, 200, 60), cRam = Color.FromArgb(146, 142, 232), cApi = Color.FromArgb(255, 112, 134);
            string vramName = s.VramTotalMb > 0 ? Math.Round(s.VramTotalMb / 1024) + "GB VRAM" : "VRAM";
            double ramT = Metrics.RamTotalMb();
            string ramName = ramT > 0 ? Math.Ceiling(ramT / 1024 / 2) * 2 + "GB RAM" : "RAM";
            int n = Math.Max(8, Math.Max(Math.Max(s.CpuName.Length, s.GpuName.Length), Math.Max(vramName.Length, ramName.Length)));
            int total = n + (Cfg.FontName == "" ? 27 : 28), row = 0;
            Func<string, string, string> V = delegate(string key, string f) { double d; return s.V.TryGetValue(key, out d) ? d.ToString(f, CultureInfo.InvariantCulture) : "--"; };
            Func<string, string> Gb = delegate(string key) { double d; return s.V.TryGetValue(key, out d) ? (d / 1024).ToString("0.0", CultureInfo.InvariantCulture) : "--"; };
            Action<string, int, Color> right = delegate(string t, int end, Color c) { var z = new Cell(t, end - t.Length, row, c); z.Right = true; cells.Add(z); };
            Func<int, bool> on = delegate(int bit) { return (Cfg.Rows & (1 << bit)) != 0; };
            Func<string, Color> heat = delegate(string key) { double d; return !s.V.TryGetValue(key, out d) ? val : d >= 90 ? Color.FromArgb(255, 60, 60) : d >= 80 ? Color.FromArgb(255, 193, 84) : val; };

            float gapY = 0;
            if (on(0))
            {
                cells.Add(new Cell((game != null ? Math.Round(game.Fps).ToString() : "--") + " FPS", 0, row, white));
                right(DateTime.Now.ToString("HH:mm:ss"), total, white);
                row++; gapY = rh * 0.7f;
            }
            Action<string, Color, string, string> line = delegate(string name, Color c, string pct, string kind)
            {
                right(name, n, c);
                right(pct, n + 4, val); cells.Add(new Cell("%", n + 5, row, val));
                if (kind == "cpu" || kind == "gpu")
                {
                    right(V(kind + "temp", "0"), n + 10, heat(kind + "temp")); cells.Add(new Cell("°C", n + 11, row, val));
                    right(V(kind + "w", "0"), n + 17, val); cells.Add(new Cell("W", n + 18, row, val));
                }
                else
                {
                    right(Gb(kind), n + 17, val); cells.Add(new Cell("GB", n + 18, row, val));
                    right(Gb(kind + "app"), n + 24, app1); cells.Add(new Cell("GB", n + 25, row, app1));
                }
                row++;
            };
            double x;
            if (on(1)) line(s.CpuName, cCpu, V("cpu", "0"), "cpu");
            if (on(2)) line(s.GpuName, cGpu, V("gpu", "0"), "gpu");
            if (on(3)) line(vramName, cGpu, s.VramTotalMb > 0 && s.V.TryGetValue("vram", out x) ? (100 * x / s.VramTotalMb).ToString("0") : "--", "vram");
            if (on(4)) line(ramName, cRam, ramT > 0 && s.V.TryGetValue("ram", out x) ? (100 * x / ramT).ToString("0") : "--", "ram");
            if (on(5))
            {
                string a = game == null ? "Sin juego" : (game.Api + (game.W > 0 ? " " + game.W + "x" + game.H : "")).Trim();
                cells.Add(new Cell(a, 0, row, cApi));
                right((game == null ? "--" : game.FrameMs.ToString("0.0", CultureInfo.InvariantCulture)) + " ms", total, cApi);
                row++;
            }
            if (s.Error != null) { cells.Add(new Cell(s.Error, 0, row, Color.FromArgb(255, 193, 84))); row++; }
            bool graph = on(6), custom = Cfg.FontName != "";
            Font font = null; StringFormat fmt = null; float shift = 0;
            if (custom)
            {
                font = Fonts.Make(Cfg.FontName, 14f * k, Cfg.FontBold, GraphicsUnit.Pixel);
                fmt = new StringFormat(StringFormat.GenericTypographic); fmt.FormatFlags |= StringFormatFlags.NoWrap;
                rh = Math.Max(16f * k, font.GetHeight() * 0.98f);
                gapY = gapY > 0 ? rh * 0.35f : 0;
                using (var tmp = new Bitmap(1, 1))
                using (var mg = Graphics.FromImage(tmp))
                {
                    cw = TextWidth(mg, "0000000000", font, fmt) / 10;
                    foreach (var c in cells)   // letras anchas: corre las columnas para que nada se corte
                        if (c.Right && c.Col + c.T.Length == n) shift = Math.Max(shift, TextWidth(mg, c.T, font, fmt) - n * cw);
                }
            }
            float textH = pad * 2 + gapY + row * rh - 2 * k, graphH = graph ? 30 * k : 0;
            int w = (int)Math.Ceiling(total * cw + shift - (custom ? 0 : pw) + pad * 2), h = (int)Math.Ceiling(Math.Max(20 * k, textH + graphH));

            string key2 = Cfg.FontName + Cfg.FontBold + k + "|" + Cfg.Opacity + "|" + hover + app.Cfg.Locked + graph + "|" + string.Join("|", cells.Select(c => c.Col + "," + c.Row + c.T + c.C.ToArgb()).ToArray());
            if (key2 != textKey || textCache == null)
            {
                if (textCache != null) textCache.Dispose();
                textCache = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(textCache))
                {
                    int alpha = Math.Max(app.Cfg.Locked ? 0 : 3, Cfg.Opacity * 255 / 100);
                    using (var b = new SolidBrush(Color.FromArgb(alpha, 8, 10, 14))) g.FillRectangle(b, 0, 0, w, h);
                    if (custom)
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        foreach (var c in cells)
                        {
                            float cx = pad + (c.Col == 0 && !c.Right ? 0 : shift) + c.Col * cw;
                            if (c.Right) cx = pad + shift + (c.Col + c.T.Length) * cw - TextWidth(g, c.T, font, fmt);
                            DrawOutlined(g, c.T, font, c.C, cx, pad + c.Row * rh + (c.Row > 0 ? gapY : 0), k, fmt);
                        }
                        g.SmoothingMode = SmoothingMode.None;
                    }
                    else for (int pass = 0; pass < 2; pass++)
                        foreach (var c in cells)
                            PixelFont.Draw(g, c.T, pad + c.Col * cw, pad + c.Row * rh + (c.Row > 0 ? gapY : 0), pw, ph, pass == 0 ? Color.Black : c.C, pass == 0);
                    if (hover && !app.Cfg.Locked)
                        using (var pen = new Pen(Color.FromArgb(190, 94, 214, 180), Math.Max(1f, k)))
                        {
                            g.DrawRectangle(pen, 0, 0, w - 1, h - 1);
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            for (int i = 1; i <= 2; i++) g.DrawLine(pen, w - 3 * k - i * 4 * k, h - 3 * k, w - 3 * k, h - 3 * k - i * 4 * k);
                        }
                }
                textKey = key2;
            }
            if (custom) { font.Dispose(); fmt.Dispose(); }
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(textCache, new Rectangle(0, 0, w, h), 0, 0, w, h, GraphicsUnit.Pixel);
                g.CompositingMode = CompositingMode.SourceOver;
                float[] hist = app.History;
                if (graph && hist.Length > 1)
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float gw = w - pad * 2, top = textH, step = gw / (App.HistoryMax - 1);
                    var pts = new PointF[hist.Length];
                    for (int i = 0; i < hist.Length; i++)
                        pts[i] = new PointF(pad + gw - (hist.Length - 1 - i) * step, top + (graphH - pad) * (1 - Math.Min(1f, hist[i] / 50f)));
                    using (var p = new Pen(Color.FromArgb(200, 0, 0, 0), 3f * k)) { p.LineJoin = LineJoin.Round; g.DrawLines(p, pts); }
                    using (var p = new Pen(Color.FromArgb(255, 150, 165), Math.Max(1f, 1.2f * k))) { p.LineJoin = LineJoin.Round; g.DrawLines(p, pts); }
                }
            }
            return bmp;
        }

        public bool WantsFastRedraw { get { return Cfg.Style == 0 && (Cfg.Rows & 64) != 0; } }

        public Bitmap Render()
        {
            if (Cfg.Style == 0) return RenderRtss();
            Snapshot snap = app.Last;
            float k = Cfg.Scale;
            int ncols; string[] grid = Grid(out ncols);
            var rows = grid.Select(id => id == "" ? null : Metrics.Get(id, snap, app.GameSlow)).ToList();
            bool arrange = (Arranging || dragCell >= 0) && !app.Cfg.Locked;
            string message = rows.Count == 0 ? "Clic derecho > Sensores" : null;

            using (var fLabel = Fonts.Make(Cfg.FontName == "" ? "Segoe UI" : Cfg.FontName, 12f * k, false, GraphicsUnit.Pixel))
            using (var fValue = Fonts.Make(Cfg.FontName == "" ? "Segoe UI" : Cfg.FontName, 13f * k, Cfg.FontBold, GraphicsUnit.Pixel))
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                float pad = 10 * k, rowH = (Cfg.Bars ? 27 : 21) * k, gap = 16 * k;
                float w, h;
                var cols = new List<float>();
                gridRows = ncols == 0 ? 1 : grid.Length / ncols; rowPx = rowH;
                edges.Clear(); edgeIds.Clear(); edgeW.Clear();
                using (var tmp = new Bitmap(1, 1))
                using (var mg = Graphics.FromImage(tmp))
                {
                    mg.TextRenderingHint = TextRenderingHint.AntiAlias;
                    if (message != null)
                    {
                        w = mg.MeasureString(message, fLabel, 9999, sf).Width + pad * 2 + 4 * k;
                        h = 20 * k + pad;
                    }
                    else
                    {
                        w = pad * 2 - gap;
                        for (int c = 0; c < ncols; c++)
                        {
                            string id = Cfg.Horizontal ? grid[c] : "col" + c;
                            float natural = Cfg.Horizontal ? 0 : ncols > 1 ? 150 * k : (Cfg.Width - 20) * k, least = 20 * k;
                            for (int i = 0; i < rows.Count; i++)
                            {
                                if (i % ncols != c || rows[i] == null) continue;
                                float lw = Math.Min(260 * k, mg.MeasureString(rows[i].Label, fLabel, 9999, sf).Width);
                                // ancho minimo para que el panel no "baile" al cambiar los digitos
                                float vw = Math.Max(mg.MeasureString(rows[i].Text, fValue, 9999, sf).Width,
                                    mg.MeasureString("100 %", fValue, 9999, sf).Width);
                                natural = Math.Max(natural, lw + 7 * k + vw);
                                least = Math.Max(least, vw + 4 * k);      // el valor siempre se ve entero
                            }
                            int chosen = Chosen(id);
                            float cw = chosen > 0 ? Math.Max(least, chosen * k) : natural;
                            cols.Add(cw); w += cw + gap;
                            edgeIds.Add(id); edgeW.Add(cw / k);
                            edges.Add(c == ncols - 1 ? w : w - pad - gap / 2 + gap);
                        }
                        h = gridRows * rowH + 10 * k;
                    }
                }

                var bmp = new Bitmap(Math.Max(1, (int)Math.Ceiling(w)), Math.Max(1, (int)Math.Ceiling(h)), PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    // alfa minimo 3: con 0 el raton atravesaria la ventana y no se podria mover
                    int alpha = Math.Max(app.Cfg.Locked ? 0 : 3, Cfg.Opacity * 255 / 100);
                    using (var path = Round(new RectangleF(0.5f, 0.5f, bmp.Width - 1, bmp.Height - 1), 8 * k))
                    {
                        using (var b = new SolidBrush(Color.FromArgb(alpha, 16, 19, 24))) g.FillPath(b, path);
                        if (hover && !app.Cfg.Locked)
                            using (var pen = new Pen(Color.FromArgb(150, 94, 214, 180), Math.Max(1f, k))) g.DrawPath(pen, path);
                    }

                    if (message != null) DrawText(g, message, fLabel, Color.FromArgb(255, 193, 84), pad, h / 2 - fLabel.Height / 2f, sf);
                    else
                    {
                        var left = new float[ncols];
                        for (int c = 0; c < ncols; c++) left[c] = c == 0 ? pad : left[c - 1] + cols[c - 1] + gap;
                        for (int i = 0; i < rows.Count; i++)
                        {
                            var r = rows[i];
                            float cw = cols[i % ncols], x = left[i % ncols];
                            float y = 5 * k + rowH * (i / ncols);
                            if (arrange)          // casillas a la vista, para saber donde soltar
                                using (var path = Round(new RectangleF(x - 5 * k, y + 1 * k, cw + 10 * k, rowH - 2 * k), 4 * k))
                                {
                                    bool target = i == overCell && dragCell >= 0 && overCell != dragCell;
                                    using (var b = new SolidBrush(target ? Color.FromArgb(90, 94, 214, 180) : Color.FromArgb(i == dragCell ? 8 : 26, 255, 255, 255))) g.FillPath(b, path);
                                    using (var pen = new Pen(Color.FromArgb(target ? 255 : 95, 94, 214, 180), Math.Max(1f, k))) g.DrawPath(pen, path);
                                }
                            if (r == null || i == dragCell) continue;
                            float vw = g.MeasureString(r.Text, fValue, 9999, sf).Width;
                            float textH = 21 * k;
                            string label = Fit(g, r.Label, fLabel, cw - vw - 6 * k, sf);
                            DrawText(g, label, fLabel, Color.FromArgb(190, 198, 208), x, y + (textH - fLabel.Height) / 2f, sf);
                            DrawText(g, r.Text, fValue, r.Level > 0 ? LevelColor(r.Level) : Color.White,
                                x + cw - vw, y + (textH - fValue.Height) / 2f, sf);
                            if (Cfg.Bars && r.Fraction >= 0)
                            {
                                var track = new RectangleF(x, y + 21.5f * k, cw, 2.5f * k);
                                using (var p = Round(track, track.Height / 2))
                                using (var b = new SolidBrush(Color.FromArgb(50, 255, 255, 255))) g.FillPath(b, p);
                                float fw = (float)(cw * r.Fraction);
                                if (fw >= 1)
                                    using (var p = Round(new RectangleF(x, track.Y, Math.Max(fw, track.Height), track.Height), track.Height / 2))
                                    using (var b = new SolidBrush(LevelColor(r.Level))) g.FillPath(b, p);
                            }
                        }
                        if (hover && !app.Cfg.Locked)      // separadores que se pueden arrastrar
                            using (var pen = new Pen(Color.FromArgb(130, 94, 214, 180), Math.Max(1f, k)))
                                for (int i = 0; i < edges.Count - 1; i++) g.DrawLine(pen, edges[i], 5 * k, edges[i], bmp.Height - 5 * k);
                    }

                    if (dragCell >= 0 && dragCell < rows.Count && rows[dragCell] != null)   // la barra que se lleva con el mouse
                    {
                        var r = rows[dragCell]; string t = r.Label + "  " + r.Text;
                        float tw = g.MeasureString(t, fLabel, 9999, sf).Width + 14 * k, th = 20 * k;
                        float tx = Math.Max(0, Math.Min(bmp.Width - tw, mouse.X - tw / 2)), ty = Math.Max(0, Math.Min(bmp.Height - th, mouse.Y - th / 2));
                        using (var path = Round(new RectangleF(tx, ty, tw, th), 5 * k))
                        using (var b = new SolidBrush(Color.FromArgb(235, 30, 92, 80))) g.FillPath(b, path);
                        DrawText(g, t, fLabel, Color.White, tx + 7 * k, ty + (th - fLabel.Height) / 2f, sf);
                    }

                    if (hover && !app.Cfg.Locked)    // agarre de la esquina
                        using (var pen = new Pen(Color.FromArgb(220, 94, 214, 180), Math.Max(1f, 1.3f * k)))
                            for (int i = 1; i <= 2; i++)
                                g.DrawLine(pen, bmp.Width - 3 * k - i * 3.5f * k, bmp.Height - 3 * k, bmp.Width - 3 * k, bmp.Height - 3 * k - i * 3.5f * k);
                }
                return bmp;
            }
        }

        static string Fit(Graphics g, string s, Font f, float max, StringFormat sf)
        {
            if (g.MeasureString(s, f, 9999, sf).Width <= max) return s;
            while (s.Length > 1 && g.MeasureString(s + "…", f, 9999, sf).Width > max) s = s.Substring(0, s.Length - 1);
            return g.MeasureString(s + "…", f, 9999, sf).Width > max ? "" : s.TrimEnd() + "…";
        }

        void DrawText(Graphics g, string t, Font f, Color c, float x, float y, StringFormat sf)
        {
            // sombra: se lee aunque el fondo sea casi transparente
            float o = Math.Max(1f, Cfg.Scale);
            using (var b = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.DrawString(t, f, b, x + o, y + o, sf);
            using (var b = new SolidBrush(c)) g.DrawString(t, f, b, x, y, sf);
        }

        public void Redraw()
        {
            if (!IsHandleCreated || IsDisposed) return;
            using (var bmp = Render())
            {
                current = bmp.Size;
                IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen);
                IntPtr hb = IntPtr.Zero, old = IntPtr.Zero;
                try
                {
                    hb = bmp.GetHbitmap(Color.FromArgb(0));
                    old = SelectObject(mem, hb);
                    var pos = new PT(Cfg.X, Cfg.Y); var size = new SZ(bmp.Width, bmp.Height); var zero = new PT(0, 0);
                    var bl = new BLEND(); bl.Alpha = 255; bl.Format = 1;
                    UpdateLayeredWindow(Handle, screen, ref pos, ref size, mem, ref zero, 0, ref bl, 2);
                }
                finally
                {
                    if (hb != IntPtr.Zero) { SelectObject(mem, old); DeleteObject(hb); }
                    DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen);
                }
            }
        }

        // --- Raton ---
        Drag HitTest(Point p)
        {
            int grip = Math.Max(12, (int)(14 * Cfg.Scale));
            if (p.X >= current.Width - grip && p.Y >= current.Height - grip) return Drag.Scale;
            if (EdgeAt(p.X) >= 0) return Drag.Width;
            if (Cfg.Style == 1 && (Arranging || ctrl)) return Drag.Cell;    // modo mover barras o Ctrl
            return Drag.Move;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            drag = HitTest(e.Location);
            startMouse = Cursor.Position; startPos = new Point(Cfg.X, Cfg.Y);
            startScale = Cfg.Scale; startSize = current;
            dragEdge = drag == Drag.Width ? EdgeAt(e.X) : -1;
            if (dragEdge >= 0) { dragId = edgeIds[dragEdge]; startWidth = (int)Math.Round(edgeW[dragEdge]); }
            if (drag == Drag.Cell)
            {
                int n, c = CellAt(e.Location); string[] g = Grid(out n);
                if (c < 0 || c >= g.Length || g[c] == "") drag = Drag.Move;      // casilla vacia: mueve el panel
                else { dragCell = overCell = c; mouse = e.Location; Redraw(); }
            }
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point m = Cursor.Position;
            int dx = m.X - startMouse.X, dy = m.Y - startMouse.Y;
            if (drag == Drag.None)
            {
                Drag t = HitTest(e.Location);
                Cursor = t == Drag.Scale ? Cursors.SizeNWSE : t == Drag.Width ? Cursors.SizeWE : t == Drag.Cell ? Cursors.Hand : Cursors.SizeAll;
                if (!hover) { hover = true; Redraw(); }
                return;
            }
            if (drag == Drag.Move) { Cfg.X = startPos.X + dx; Cfg.Y = startPos.Y + dy; }
            else if (drag == Drag.Cell) { mouse = e.Location; overCell = CellAt(mouse); }
            else if (drag == Drag.Width) SetWidth(dragId, (int)(startWidth + dx / Cfg.Scale));
            else
            {
                float f = Math.Max((startSize.Width + dx) / (float)startSize.Width, (startSize.Height + dy) / (float)startSize.Height);
                Cfg.Scale = Math.Max(MinScale, Math.Min(MaxScale, startScale * f));
            }
            Redraw();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right && drag == Drag.None) { app.ShowPanelMenu(this); return; }
            if (drag == Drag.Cell)
            {
                int from = dragCell;
                dragCell = overCell = -1;
                if (new Rectangle(Point.Empty, current).Contains(e.Location)) MoveCell(from, CellAt(e.Location));   // soltar afuera cancela
                drag = Drag.None; Capture = false; app.Cfg.Save(); Redraw();
                return;
            }
            if (drag != Drag.None) { drag = Drag.None; Capture = false; app.Cfg.Save(); }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Cfg.Scale = Math.Max(MinScale, Math.Min(MaxScale, Cfg.Scale * (e.Delta > 0 ? 1.06f : 1 / 1.06f)));
            Redraw(); app.Cfg.Save();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (drag == Drag.None && hover) { hover = false; Redraw(); }
        }
    }

    // ---------- Atajos globales ----------
    class HotkeyWindow : NativeWindow
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        public event Action<int> Pressed;
        public HotkeyWindow()
        {
            var cp = new CreateParams(); cp.Caption = "MonitorOverlayKeys"; CreateHandle(cp);
            RegisterHotKey(Handle, 1, 0x4006, (uint)Keys.F9);    // Ctrl+Shift, sin repeticion
            RegisterHotKey(Handle, 2, 0x4006, (uint)Keys.F10);
            RegisterHotKey(Handle, 3, 0x4006, (uint)Keys.F11);
            RegisterHotKey(Handle, 4, 0x4006, (uint)Keys.F8);
        }
        // Mover y cambiar tamano dentro del juego. Solo activos con el juego al frente,
        // para no quitarle Ctrl+Shift+flechas a otros programas.
        static readonly Keys[] game = { Keys.Left, Keys.Right, Keys.Up, Keys.Down, Keys.PageUp, Keys.PageDown };
        bool gameOn;
        public void GameKeys(bool on)
        {
            if (on == gameOn) return;
            gameOn = on;
            for (int i = 0; i < game.Length; i++)
                if (on) RegisterHotKey(Handle, 10 + i, 6, (uint)game[i]); else UnregisterHotKey(Handle, 10 + i);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && Pressed != null) Pressed(m.WParam.ToInt32());
            base.WndProc(ref m);
        }
        public void Close() { GameKeys(false); UnregisterHotKey(Handle, 3); UnregisterHotKey(Handle, 4); UnregisterHotKey(Handle, 1); UnregisterHotKey(Handle, 2); DestroyHandle(); }
    }

    // ---------- Actualizaciones ----------
    // Mira la ultima version publicada en GitHub. Nunca se instala sin que el usuario lo acepte.
    public class Updater
    {
        public const string Repo = "PhamNukz/Monitor-Overlay";
        public const string Page = "https://github.com/" + Repo + "/releases/latest";
        public static string Api = "https://api.github.com/repos/" + Repo + "/releases/latest";
        public static string Prefix = "https://github.com/" + Repo + "/releases/download/";
        public static Version Current { get { return Assembly.GetExecutingAssembly().GetName().Version; } }
        public Version New; public string Notes = "", Error = "";
        string url, sha; long size;

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2, GitHub lo exige
            var w = new WebClient(); w.Encoding = Encoding.UTF8;
            w.Headers["User-Agent"] = "MonitorOverlay/" + Current.ToString(3);
            return w;
        }

        public bool Check()
        {
            try { string t; using (var w = Client()) t = w.DownloadString(Api); return Read(t); }
            catch (Exception e) { Error = e.Message; return false; }
        }

        public bool Read(string json)
        {
            var g = (IDictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
            Version v;
            if (!Version.TryParse(((string)g["tag_name"]).TrimStart('v', 'V'), out v)) return false;
            v = new Version(v.Major, v.Minor, Math.Max(0, v.Build), 0);
            if (v <= Current) return false;
            foreach (IDictionary<string, object> a in (System.Collections.IEnumerable)g["assets"])
            {
                string u = (string)a["browser_download_url"]; object dg;
                if ((string)a["name"] != "MonitorOverlay.exe" || !u.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) continue;
                url = u; size = Convert.ToInt64(a["size"]);
                sha = a.TryGetValue("digest", out dg) && dg is string && ((string)dg).StartsWith("sha256:") ? ((string)dg).Substring(7) : null;
                Notes = g.ContainsKey("body") ? (g["body"] as string ?? "").Trim() : "";
                New = v;
                return true;
            }
            return false;
        }

        // Descarga, comprueba y reemplaza. Un .exe en uso no se puede borrar, pero si renombrar.
        public void Install(string exe)
        {
            byte[] b; using (var w = Client()) b = w.DownloadData(url);
            Verify(b);
            string fresh = exe + ".nuevo", old = exe + ".viejo";
            File.WriteAllBytes(fresh, b);
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            try { File.Move(fresh, exe); } catch { File.Move(old, exe); throw; }
        }

        public void Verify(byte[] b)
        {
            if (b.Length != size || b.Length < 2 || b[0] != 'M' || b[1] != 'Z') throw new Exception("La descarga llegó incompleta.");
            if (sha == null) throw new Exception("GitHub no entregó la huella del archivo para comprobarlo.");
            using (var h = SHA256.Create())
                if (!BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").Equals(sha, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("La descarga no coincide con la publicada.");
        }
    }

    // ---------- Aplicacion ----------
    public class App : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public readonly AppConfig Cfg;
        public const int HistoryMax = 160;
        public volatile Snapshot Last = new Snapshot();
        public GameInfo GameSlow;                 // se refresca al ritmo de los numeros
        public float[] History = new float[0];    // tiempos de cuadro recientes
        readonly Queue<float> hist = new Queue<float>();
        volatile int gamePid; volatile bool stop;
        int lastSlow, ticks, lastGame, awayTicks;
        string lastExe = "", returnTo = ""; int autoPid, seenPid;
        int playPid, playTicks, goneAt; string playExe = ""; bool autoHidden;
        volatile bool useRtss; bool exclusive;
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        Thread worker; bool osdUsed = true; volatile bool osdOk = true;
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        readonly List<Panel> panels = new List<Panel>();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly HotkeyWindow keys = new HotkeyWindow();
        ContextMenuStrip menu;
        Updater update; bool notify, checking, updateBalloon;
        readonly System.Windows.Forms.Timer updateTimer = new System.Windows.Forms.Timer();
        SynchronizationContext ui;
        volatile bool hidden;

        public App() : this(false) { }

        public App(bool wait)
        {
            Cfg = AppConfig.Load();
            Cfg.Save();          // deja el respaldo hecho desde el primer inicio
            GameSlow = Rtss.Read();
            if (GameSlow != null) gamePid = GameSlow.Pid;
            Last = Collector.Collect(NeedsGameMemory() ? gamePid : 0);
            foreach (var p in Cfg.Panels) Open(p);
            // los sensores se leen en otro hilo para que mover el panel sea fluido
            var th = new Thread(delegate()
            {
                while (!stop)
                {
                    bool moved = wake.WaitOne(Cfg.IntervalMs);
                    if (stop) break;
                    try
                    {
                        if (!moved && !hidden) Last = Collector.Collect(NeedsGameMemory() ? gamePid : 0);
                        if ((useRtss || Cfg.GameMode == 2) && !hidden)
                        {
                            int rows = Cfg.Panels.Count > 0 ? Cfg.Panels[0].Rows : 127;
                            string face = Cfg.Panels.Count > 0 ? Cfg.Panels[0].FontName : "";
                            osdOk = Osd.Write(Osd.Compose(Cfg, rows, Last, GameSlow, face, Cfg.Panels.Count > 0 && Cfg.Panels[0].FontBold), (rows & 64) != 0, 34);
                            osdUsed = true;
                        }
                        else if (osdUsed) { Osd.Release(); osdUsed = false; }
                    }
                    catch { }
                }
            });
            th.IsBackground = true; th.Priority = ThreadPriority.BelowNormal; worker = th; th.Start();

            tray.Icon = MakeIcon();
            TrayText();
            tray.ContextMenuStrip = new ContextMenuStrip();
            tray.ContextMenuStrip.Items.Add("-");
            tray.ContextMenuStrip.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                tray.ContextMenuStrip.Items.Clear();
                AddGeneral(tray.ContextMenuStrip.Items);
                e.Cancel = false;
            };
            tray.DoubleClick += delegate { SetLocked(!Cfg.Locked); };
            tray.Visible = true;

            keys.Pressed += OnKey;
            timer.Interval = 50;
            timer.Tick += delegate { Tick(); };
            timer.Start();
            if (wait && Cfg.OpenWithGame && Cfg.Profiles.Any(x => x.Game != "")) EnterWait(); else ApplyVisibility();
            // si el programa cambio de carpeta o de nombre, el inicio con Windows lo sigue
            if (!Program.Testing && AutoStartAny() && !AutoStart()) SetAutoStart(true);

            ui = SynchronizationContext.Current;
            tray.BalloonTipClicked += delegate { if (updateBalloon) { updateBalloon = false; Update(); } };
            updateTimer.Interval = 15000;      // poco despues de abrir y luego cada 6 horas
            updateTimer.Tick += delegate { updateTimer.Interval = 6 * 60 * 60 * 1000; CheckUpdates(false); };
            if (!Program.Testing) updateTimer.Start();
        }

        void Tick()
        {
            if (Program.ShowRequest != null && Program.ShowRequest.WaitOne(0) && hidden) { ToggleHidden(); return; }
            if (waiting) { LookForGame(); return; }
            GameInfo g = Rtss.Read();
            gamePid = g != null ? g.Pid : 0;
            int front = 0; GetWindowThreadProcessId(GetForegroundWindow(), out front);
            if (g != null && front == g.Pid)
            {
                lastGame = g.Pid;
                if (g.Exe != "") lastExe = g.Exe;
                if (playPid != g.Pid) { playPid = g.Pid; playExe = g.Exe; playTicks = 0; }
                playTicks++; goneAt = 0;
                if (autoHidden)                 // se habia ocultado al cerrar el juego: vuelve al abrir otro
                {
                    autoHidden = false; hidden = false;
                    if (!AutoProfile(g)) { ApplyVisibility(); wake.Set(); }
                    return;
                }
                if (AutoProfile(g)) return;
            }
            // si el juego deja de dibujar un momento (pantalla de carga) sigue contando como juego
            bool isGame = front != 0 && front == lastGame;
            if (isGame) awayTicks = 0; else awayTicks++;
            if (notify && !isGame)             // el aviso espera a que salgas del juego
            {
                notify = false; updateBalloon = true;
                tray.ShowBalloonTip(8000, "Monitor Overlay " + update.New.ToString(3), "Hay una versión nueva. Haz clic aquí para actualizar.", ToolTipIcon.Info);
            }
            // al salir de pantalla completa espera medio segundo antes de mostrar el panel
            bool now = isGame || (useRtss && awayTicks < 10);
            if (!now) exclusive = false;
            else if (isGame && ticks % 4 == 0) { int q; exclusive = SHQueryUserNotificationState(out q) == 0 && q == 3; }
            // el panel propio se queda sobre el juego; RivaTuner solo si es pantalla completa exclusiva
            bool rtss = now && (Cfg.GameMode == 2 || (Cfg.GameMode == 0 && exclusive));
            keys.GameKeys(rtss && isGame && !hidden);
            if (rtss != useRtss) { useRtss = rtss; ticks++; ApplyVisibility(); wake.Set(); return; }
            if (g != null) { hist.Enqueue((float)g.FrameMs); while (hist.Count > HistoryMax) hist.Dequeue(); }
            else if (hist.Count > 0) hist.Clear();
            ticks++;
            bool slow = unchecked(Environment.TickCount - lastSlow) >= Cfg.IntervalMs;
            if (slow)
            {
                lastSlow = Environment.TickCount; GameSlow = g;
                if (playPid != 0 && CheckGameClosed()) return;
                if (autoPid != 0 && autoPid != playPid && !Running(autoPid))      // se cerro el juego: vuelve al perfil que habia antes
                {
                    Profile back = Cfg.Find(returnTo);
                    autoPid = 0; returnTo = "";
                    if (back != null && back != Cfg.Active) { Switch(back); return; }
                }
            }
            bool fast = g != null && ticks % 2 == 0;
            if ((!slow && !fast) || !PanelsShown) return;
            History = hist.ToArray();
            bool menuOpen = (menu != null && menu.Visible) || tray.ContextMenuStrip.Visible;
            foreach (var p in panels)
            {
                if (slow || p.WantsFastRedraw) p.Redraw();
                if (slow && !menuOpen) p.KeepOnTop();
            }
        }

        Panel Open(PanelConfig c)
        {
            var p = new Panel(this, c);
            panels.Add(p);
            p.Show();
            return p;
        }

        static Icon MakeIcon()
        {
            using (var b = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.FromArgb(16, 19, 24));
                    using (var br = new SolidBrush(Color.FromArgb(94, 214, 180)))
                    {
                        g.FillRectangle(br, 5, 17, 5, 10);
                        g.FillRectangle(br, 13, 10, 5, 17);
                        g.FillRectangle(br, 21, 5, 5, 22);
                    }
                }
                return Icon.FromHandle(b.GetHicon());
            }
        }

        void SetLocked(bool v)
        {
            Cfg.Locked = v; Cfg.Save();
            foreach (var p in panels) p.ApplyLock();
        }

        public void ToggleHidden()
        {
            if (waiting) LeaveWait();
            hidden = !hidden; autoHidden = false;
            ApplyVisibility();
            wake.Set();
        }

        bool PanelsShown { get { return !hidden && !useRtss; } }

        void ApplyVisibility()
        {
            bool show = PanelsShown;
            foreach (var p in panels) p.Visible = show;
            if (show) { lastSlow = 0; Tick(); }
        }

        public List<Panel> Panels { get { return panels; } }
        public void CloseMenu() { if (menu != null) menu.Close(); }

        // la memoria que usa el juego solo sale en el diseno RivaTuner
        bool NeedsGameMemory()
        {
            if (useRtss || Cfg.GameMode == 2) return true;
            var list = Cfg.Panels;
            for (int i = 0; i < list.Count; i++) if (list[i].Style == 0 && (list[i].Rows & 24) != 0) return true;
            return false;
        }

        // ---- Perfiles ----
        static bool Running(int pid)
        {
            try { using (var p = Process.GetProcessById(pid)) return !p.HasExited; }
            catch (ArgumentException) { return false; }
            catch { return true; }       // sin permiso para consultarlo: sigue abierto
        }

        // ---- Abrir y cerrar junto con el juego ----
        bool waiting;
        public bool Waiting { get { return waiting; } }

        void EnterWait()
        {
            waiting = true; hidden = true; autoHidden = false;
            playPid = autoPid = seenPid = 0; returnTo = "";
            timer.Interval = 2000;            // solo mira si ya se abrio el juego
            keys.GameKeys(false);
            ApplyVisibility(); TrayText(); wake.Set();
        }

        void LeaveWait() { waiting = false; timer.Interval = 50; TrayText(); }

        void LookForGame()
        {
            foreach (var x in Cfg.Profiles)
            {
                if (x.Game == "") continue;
                int pid = 0;
                try
                {
                    Process[] found = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(x.Game));
                    if (found.Length > 0) pid = found[0].Id;
                    foreach (var f in found) f.Dispose();
                }
                catch { }
                if (pid == 0) continue;
                LeaveWait();
                hidden = false;
                playPid = seenPid = pid; playExe = x.Game; playTicks = 0; goneAt = 0;
                if (x != Cfg.Active) { returnTo = Cfg.ActiveProfile; autoPid = pid; Switch(x); }
                else { ApplyVisibility(); wake.Set(); }
                return;
            }
        }

        void SetOpenWithGame(bool on)
        {
            Cfg.OpenWithGame = on; Cfg.Save();
            SetAutoStart(on);
            if (on)
            {
                Cfg.Active.OnClose = 0; Cfg.Save(); updateBalloon = false;
                tray.ShowBalloonTip(7000, "Monitor Overlay", "Desde ahora parte con Windows y espera junto al reloj, sin panel. Aparece al abrir tu juego y se va al cerrarlo.", ToolTipIcon.Info);
            }
        }

        public void Playing(int pid, string exe, int ticks) { playPid = pid; playExe = exe; playTicks = ticks; goneAt = 0; }
        public bool Hidden { get { return hidden; } }
        public bool Closed { get { return stop; } }

        // Espera unos segundos tras cerrarse el juego: algunos se reinician solos o tienen otra ventana abierta
        bool CheckGameClosed()
        {
            if (Running(playPid)) { goneAt = 0; return false; }
            int now = Environment.TickCount;
            if (goneAt == 0) { goneAt = now == 0 ? 1 : now; return false; }
            if (unchecked(now - goneAt) < 4000) return false;
            goneAt = 0;
            try
            {
                Process[] same = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(playExe));
                int other = same.Length > 0 ? same[0].Id : 0;
                foreach (var x in same) x.Dispose();
                if (other != 0) { if (autoPid == playPid) autoPid = other; seenPid = playPid = other; return false; }
            }
            catch { }

            int ticks = playTicks, pid = playPid;
            playPid = 0; playTicks = 0;
            Profile act = Cfg.Active;
            bool linked = act.Game != "" && string.Equals(act.Game, playExe, StringComparison.OrdinalIgnoreCase);
            // RivaTuner tambien ve programas que no son juegos: sin vinculo, solo cuenta si estuvo al frente 10 segundos
            int action = !linked && ticks < 200 ? 3 : act.OnClose != 0 ? act.OnClose : linked ? 1 : 2;
            Profile back = null;
            if (autoPid == pid && pid != 0) { back = Cfg.Find(returnTo); autoPid = 0; returnTo = ""; if (back == act) back = null; }

            if (action == 1)
            {
                if (Cfg.OpenWithGame && linked)
                {
                    hidden = true;
                    if (back != null) Switch(back);
                    EnterWait();
                    return true;
                }
                if (back != null) { Cfg.Store(); Cfg.Use(back); }     // al abrirlo otra vez parte con el perfil de siempre
                Quit();
                return true;
            }
            if (action == 2 && !hidden)
            {
                hidden = true; autoHidden = true;
                if (back != null) Switch(back); else { ApplyVisibility(); wake.Set(); }
                updateBalloon = false;
                tray.ShowBalloonTip(4000, "Monitor Overlay", "Se ocultó porque cerraste el juego. Vuelve solo al abrir uno, o con Ctrl+Shift+F10.", ToolTipIcon.Info);
                return true;
            }
            if (back != null) { Switch(back); return true; }
            return false;
        }

        // Al entrar a un juego que tiene perfil, lo activa. Una vez por partida: si lo cambias a mano, se respeta.
        public bool AutoProfile(GameInfo g)
        {
            if (g.Pid == seenPid || g.Exe == "") return false;
            seenPid = g.Pid;
            Profile x = Cfg.Profiles.FirstOrDefault(y => y.Game != "" && string.Equals(y.Game, g.Exe, StringComparison.OrdinalIgnoreCase));
            if (x == null || x == Cfg.Active) return false;
            if (autoPid == 0) returnTo = Cfg.ActiveProfile;
            autoPid = g.Pid;
            Switch(x);
            return true;
        }

        void Switch(Profile x)
        {
            Cfg.Store();
            Cfg.Use(x);
            foreach (var p in panels) p.Close();
            panels.Clear();
            foreach (var c in Cfg.Panels) Open(c);
            if (hidden) foreach (var p in panels) p.Visible = false;
            useRtss = false;             // el siguiente ciclo decide quien dibuja
            Cfg.Save();
            TrayText();
            ApplyVisibility();
            wake.Set();
        }

        public void UseProfile(Profile x)
        {
            autoPid = 0; returnTo = "";  // elegido a mano: no volver solo
            if (x != Cfg.Active) Switch(x);
        }

        void NextProfile()
        {
            if (Cfg.Profiles.Count > 1) UseProfile(Cfg.Profiles[(Cfg.Profiles.IndexOf(Cfg.Active) + 1) % Cfg.Profiles.Count]);
        }

        void TrayText()
        {
            string t = "Monitor Overlay - " + (waiting ? "esperando tu juego" : Cfg.ActiveProfile);
            tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;    // limite de Windows
        }

        string AskName(string title, string initial, Profile self)
        {
            using (var f = new NameBox(title, initial, delegate(string n)
            {
                Profile other = Cfg.Find(n);
                return n == "" ? "Escribe un nombre." : other != null && other != self ? "Ya existe un perfil con ese nombre." : null;
            }))
                return f.ShowDialog() == DialogResult.OK ? f.Value : null;
        }

        public void NewProfile(string name)
        {
            UseProfile(Cfg.Add(name));
        }

        public void DeleteProfile(Profile x)
        {
            if (Cfg.Profiles.Count < 2) return;
            if (x == Cfg.Active) UseProfile(Cfg.Profiles.First(y => y != x));
            Cfg.Profiles.Remove(x);
            Cfg.Save();
        }

        public void LinkGame(Profile x, string exe)
        {
            foreach (var y in Cfg.Profiles) if (string.Equals(y.Game, exe, StringComparison.OrdinalIgnoreCase)) y.Game = "";
            x.Game = exe;
            Cfg.Save();
        }

        ToolStripMenuItem ProfileMenu()
        {
            Func<string, string> esc = delegate(string t) { return t.Replace("&", "&&"); };
            Profile act = Cfg.Active;
            var m = new ToolStripMenuItem("Perfil: " + esc(act.Name));
            m.ShortcutKeyDisplayString = "Ctrl+Shift+F8";
            foreach (var y in Cfg.Profiles)
            {
                Profile x = y;
                m.DropDownItems.Add(Item(esc(x.Name) + (x.Game == "" ? "" : "   (" + esc(x.Game) + ")"), x == act, delegate { UseProfile(x); }));
            }
            m.DropDownItems.Add(new ToolStripSeparator());
            m.DropDownItems.Add(Item("Nuevo perfil...", false, delegate
            {
                int k = Cfg.Profiles.Count + 1; while (Cfg.Find("Perfil " + k) != null) k++;
                string n = AskName("Nuevo perfil", "Perfil " + k, null);
                if (n != null) NewProfile(n);
            }));
            m.DropDownItems.Add(Item("Cambiar nombre...", false, delegate
            {
                string n = AskName("Cambiar nombre", act.Name, act);
                if (n == null) return;
                if (returnTo == act.Name) returnTo = n;
                bool current = act == Cfg.Active;
                act.Name = n; if (current) Cfg.ActiveProfile = n;
                Cfg.Save(); TrayText();
            }));
            if (act.Game != "")
                m.DropDownItems.Add(Item("Se activa solo con " + esc(act.Game), true, delegate { act.Game = ""; Cfg.Save(); }));
            else
            {
                string exe = lastExe;
                var link = Item(exe == "" ? "Activar solo con un juego (abre el juego primero)" : "Activar solo al abrir " + esc(exe), false, delegate { LinkGame(act, exe); });
                link.Enabled = exe != "";
                m.DropDownItems.Add(link);
            }
            var end = new ToolStripMenuItem("Al cerrar el juego");
            string[] ends = { act.Game != "" ? "Automático: cerrar el overlay" : "Automático: ocultarlo junto al reloj", "Cerrar el overlay", "Ocultarlo junto al reloj", "Dejarlo a la vista" };
            for (int i = 0; i < ends.Length; i++)
            {
                int v = i;
                end.DropDownItems.Add(Item(ends[i], act.OnClose == v, delegate { act.OnClose = v; Cfg.Save(); }));
            }
            m.DropDownItems.Add(end);
            bool anyLink = Cfg.Profiles.Any(x => x.Game != "");
            var owg = Item(anyLink ? "Abrir y cerrar junto con el juego" : "Abrir y cerrar junto con el juego (vincula un perfil primero)", Cfg.OpenWithGame, delegate { SetOpenWithGame(!Cfg.OpenWithGame); });
            owg.Enabled = anyLink || Cfg.OpenWithGame;
            m.DropDownItems.Add(owg);
            var del = Item("Eliminar este perfil", false, delegate
            {
                if (MessageBox.Show("¿Eliminar el perfil \"" + act.Name + "\"? No se puede deshacer.", "Monitor Overlay",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) DeleteProfile(act);
            });
            del.Enabled = Cfg.Profiles.Count > 1;
            m.DropDownItems.Add(del);
            return m;
        }

        public void SetGameMode(int m)
        {
            Cfg.GameMode = m; Cfg.Save();
            hidden = false;
            useRtss = false;       // el siguiente ciclo decide quien dibuja
            ApplyVisibility();
            wake.Set();
        }

        public void PickFont(Panel p)
        {
            string old = p.Cfg.FontName; bool oldBold = p.Cfg.FontBold;
            using (var f = new FontPicker(old, oldBold))
            {
                f.Changed += delegate { p.Cfg.FontName = f.FontFace; p.Cfg.FontBold = f.Bold; p.Redraw(); wake.Set(); };
                if (f.ShowDialog() != DialogResult.OK) { p.Cfg.FontName = old; p.Cfg.FontBold = oldBold; }
            }
            Changed(p); wake.Set();
        }

        void OnKey(int id)
        {
            if (id == 1) { SetLocked(!Cfg.Locked); return; }
            if (id == 2) { ToggleHidden(); return; }
            if (id == 4) { NextProfile(); return; }
            if (id == 3) { SetGameMode(useRtss || Cfg.GameMode == 2 ? 1 : 2); return; }
            if (id == 10) Cfg.OsdX = Math.Max(0, Cfg.OsdX - 10);
            if (id == 11) Cfg.OsdX = Math.Min(8000, Cfg.OsdX + 10);
            if (id == 12) Cfg.OsdY = Math.Max(0, Cfg.OsdY - 10);
            if (id == 13) Cfg.OsdY = Math.Min(8000, Cfg.OsdY + 10);
            if (id == 14) Cfg.OsdSize = Math.Min(400, Cfg.OsdSize + 10);
            if (id == 15) Cfg.OsdSize = Math.Max(30, Cfg.OsdSize - 10);
            Cfg.Save(); wake.Set();
        }

        static ToolStripMenuItem Item(string text, bool check, Action act)
        {
            var i = new ToolStripMenuItem(text);
            i.Checked = check;
            if (act != null) i.Click += delegate { act(); };
            return i;
        }

        public void ShowPanelMenu(Panel p)
        {
            if (menu != null) menu.Dispose();
            menu = new ContextMenuStrip();
            bool keep = false;   // al marcar sensores el menu queda abierto

            var style = new ToolStripMenuItem("Diseño");
            style.DropDownItems.Add(Item("RivaTuner", p.Cfg.Style == 0, delegate { p.Cfg.Style = 0; Changed(p); }));
            style.DropDownItems.Add(Item("Barras", p.Cfg.Style == 1, delegate { p.Cfg.Style = 1; Changed(p); }));
            menu.Items.Add(style);

            var sensors = new ToolStripMenuItem("Sensores");
            Action<ToolStripItemCollection, string, string> add = delegate(ToolStripItemCollection to, string id, string text)
            {
                var it = new ToolStripMenuItem(text);
                it.Checked = p.Cfg.Metrics.Contains(id);
                it.MouseDown += delegate { keep = true; };
                it.Click += delegate
                {
                    if (!p.Cfg.Metrics.Remove(id)) p.Cfg.Metrics.Add(id);
                    it.Checked = p.Cfg.Metrics.Contains(id);
                    Cfg.Save(); p.Redraw();
                };
                to.Add(it);
            };
            foreach (var m in Metrics.Known)
                add(sensors.DropDownItems, m.Id, m.Label);
            var others = new ToolStripMenuItem("Todos los de Afterburner");
            foreach (var s in Last.Sensors)
                if (s.Name != "")
                    add(others.DropDownItems, s.Name, s.LocalName + (s.Units != "" ? "  [" + s.Units + "]" : ""));
            others.Enabled = others.DropDownItems.Count > 0;
            sensors.DropDownItems.Add(new ToolStripSeparator());
            sensors.DropDownItems.Add(others);
            ToolStripDropDownClosingEventHandler closing = delegate(object o, ToolStripDropDownClosingEventArgs e)
            {
                if (keep && e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true;
                else keep = false;
            };
            menu.Closing += closing; sensors.DropDown.Closing += closing; others.DropDown.Closing += closing;
            var lines = new ToolStripMenuItem("Líneas visibles");
            string[] names = { "FPS y hora", "CPU", "GPU", "VRAM", "RAM", "API y resolución", "Gráfico de tiempo de cuadro" };
            for (int i = 0; i < names.Length; i++)
            {
                int bit = 1 << i;
                var it = new ToolStripMenuItem(names[i]);
                it.Checked = (p.Cfg.Rows & bit) != 0;
                it.MouseDown += delegate { keep = true; };
                it.Click += delegate { p.Cfg.Rows ^= bit; it.Checked = (p.Cfg.Rows & bit) != 0; Changed(p); };
                lines.DropDownItems.Add(it);
            }
            lines.DropDown.Closing += closing;
            menu.Items.Add(p.Cfg.Style == 0 ? lines : sensors);

            if (p.Cfg.Style == 1)
            {
                var layout = new ToolStripMenuItem("Distribución");
                // todas las tablas posibles con los sensores elegidos: 6 filas de 1, 3 filas de 2, 2 filas de 3...
                int count = p.Cfg.Metrics.Count, now = p.Cfg.Horizontal ? count : p.Cfg.Cells.Count > 0 ? p.Cfg.Columns : Math.Min(count, p.Cfg.Columns);
                for (int c = 1; c <= Math.Min(count, Panel.MaxColumns); c++)
                {
                    int n = c;
                    layout.DropDownItems.Add(Item(Panel.TableName(count, n), now == n,
                        delegate { p.SetTable(n); Changed(p); }));
                }
                if (count == 0) layout.Enabled = false;
                layout.DropDownItems.Add(new ToolStripSeparator());
                var reset = Item("Restablecer anchos", false, delegate { p.Cfg.Widths.Clear(); Changed(p); });
                reset.Enabled = p.Cfg.Widths.Count > 0;
                layout.DropDownItems.Add(Item("Agregar una fila", false, delegate { p.AddRow(); p.Arranging = true; Changed(p); }));
                var noRows = Item("Quitar filas vacías", false, delegate { p.RemoveEmptyRows(); Changed(p); });
                noRows.Enabled = p.HasEmptyRow;
                layout.DropDownItems.Add(noRows);
                layout.DropDownItems.Add(reset);
                menu.Items.Add(layout);
                var arr = Item(p.Arranging ? "Listo, dejar de mover barras" : "Mover barras de lugar", p.Arranging, delegate { p.Arranging = !p.Arranging; p.Redraw(); });
                arr.ShortcutKeyDisplayString = "Ctrl+arrastrar";
                arr.Enabled = !Cfg.Locked;
                menu.Items.Add(arr);
            }
            if (p.Cfg.Style == 1) menu.Items.Add(Item("Mostrar barras", p.Cfg.Bars, delegate { p.Cfg.Bars = !p.Cfg.Bars; Changed(p); }));

            var size = new ToolStripMenuItem("Tamaño");
            foreach (int s in new[] { 50, 75, 100, 125, 150, 200, 300 })
            {
                int v = s;
                size.DropDownItems.Add(Item(v + " %", Math.Abs(p.Cfg.Scale * 100 - v) < 1, delegate { p.Cfg.Scale = v / 100f; Changed(p); }));
            }
            menu.Items.Add(size);

            var letter = new ToolStripMenuItem("Letra");
            Action<string, string> face = delegate(string id, string text)
            {
                var it = Item(text, p.Cfg.FontName == id, delegate { p.Cfg.FontName = id; Changed(p); wake.Set(); });
                if (id != "") it.Font = Fonts.Make(id, it.Font.SizeInPoints, false, GraphicsUnit.Point);
                letter.DropDownItems.Add(it);
            };
            face("", p.Cfg.Style == 0 ? "Pixelada (RivaTuner)" : "Predeterminada");
            foreach (string id in new[] { "Consolas", "Cascadia Mono", "Lucida Console", "Bahnschrift", "Segoe UI", "Verdana", "Impact" })
                if (Fonts.Exists(id)) face(id, id);
            letter.DropDownItems.Add(new ToolStripSeparator());
            letter.DropDownItems.Add(Item("Negrita", p.Cfg.FontBold, delegate { p.Cfg.FontBold = !p.Cfg.FontBold; Changed(p); wake.Set(); }));
            letter.DropDownItems.Add(Item("Elegir otra...", false, delegate { PickFont(p); }));
            menu.Items.Add(letter);

            var op = new ToolStripMenuItem("Fondo");
            foreach (int s in new[] { 0, 25, 50, 75, 100 })
            {
                int v = s;
                op.DropDownItems.Add(Item(v == 0 ? "Sin fondo" : v + " %", p.Cfg.Opacity == v, delegate { p.Cfg.Opacity = v; Changed(p); }));
            }
            menu.Items.Add(op);
            menu.Items.Add(new ToolStripSeparator());
            var del = Item("Eliminar este panel", false, delegate
            {
                Cfg.Panels.Remove(p.Cfg); panels.Remove(p); Cfg.Save(); p.Close();
            });
            if (panels.Count > 1) { menu.Items.Add(del); menu.Items.Add(new ToolStripSeparator()); }
            AddGeneral(menu.Items);

            Panel.SetForegroundWindow(p.Handle);
            menu.Show(Cursor.Position);
        }

        void Changed(Panel p) { p.Redraw(); Cfg.Save(); }

        public void CheckUpdates(bool manual)
        {
            if (checking) return;
            checking = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                var u = new Updater();
                bool found = u.Check();
                ui.Post(delegate
                {
                    checking = false;
                    if (found)
                    {
                        if (update == null || update.New != u.New) notify = !manual;
                        update = u;
                        if (manual) Update();
                    }
                    else if (manual)
                        MessageBox.Show(u.Error == "" ? "Ya tienes la última versión (" + Updater.Current.ToString(3) + ")."
                            : "No pude consultar GitHub: " + u.Error, "Monitor Overlay");
                }, null);
            });
        }

        void Update()
        {
            if (update == null) return;
            string notes = update.Notes.Length > 900 ? update.Notes.Substring(0, 900) + "..." : update.Notes;
            if (MessageBox.Show("Versión " + update.New.ToString(3) + (notes == "" ? "" : "\n\n" + notes)
                + "\n\nEl overlay se cierra y vuelve a abrirse solo. Tu posición, letra y ajustes se mantienen.\n\n¿Actualizar ahora?",
                "Monitor Overlay", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string exe = Application.ExecutablePath;
            try { Cursor.Current = Cursors.WaitCursor; update.Install(exe); }
            catch (Exception e)
            {
                if (MessageBox.Show("No se pudo actualizar: " + e.Message + "\n\n¿Abrir la página para descargarla a mano?",
                    "Monitor Overlay", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes) Process.Start(Updater.Page);
                return;
            }
            Process.Start(exe, "--actualizado");
            Quit();
        }

        void AddGeneral(ToolStripItemCollection it)
        {
            it.Add(ProfileMenu());
            var l = Item("Fijar para jugar (los clics lo atraviesan)", Cfg.Locked, delegate { SetLocked(!Cfg.Locked); });
            l.ShortcutKeyDisplayString = "Ctrl+Shift+F9";
            it.Add(l);
            var h = Item(hidden ? "Mostrar" : "Ocultar", false, ToggleHidden);
            h.ShortcutKeyDisplayString = "Ctrl+Shift+F10";
            it.Add(h);
            var gm = new ToolStripMenuItem("Dentro del juego");
            gm.DropDownItems.Add(Item("Automático (recomendado)", Cfg.GameMode == 0, delegate { SetGameMode(0); }));
            gm.DropDownItems.Add(Item("Siempre mi panel", Cfg.GameMode == 1, delegate { SetGameMode(1); }));
            gm.DropDownItems.Add(Item("Siempre RivaTuner (pantalla completa exclusiva)", Cfg.GameMode == 2, delegate { SetGameMode(2); }));
            gm.ShortcutKeyDisplayString = "Ctrl+Shift+F11";
            it.Add(gm);
            if (Cfg.GameMode == 2 && !osdOk) { var w = Item("RivaTuner no está abierto o es muy antiguo", false, null); w.Enabled = false; it.Add(w); }
            it.Add(Item("Volver a la esquina", false, delegate
            {
                Cfg.OsdX = Cfg.OsdY = 10; Cfg.OsdSize = 100; wake.Set();
                var b = Screen.PrimaryScreen.WorkingArea; int n = 0;
                foreach (var p in panels) { p.Cfg.X = b.X + 40 + n * 30; p.Cfg.Y = b.Y + 40 + n * 30; n++; p.Redraw(); }
                Cfg.Save();
            }));
            it.Add(Item("Iniciar con Windows", AutoStart(), delegate { SetAutoStart(!AutoStart()); }));
            if (Last.Error != null) it.Add(Item("Abrir MSI Afterburner", false, OpenAfterburner));
            it.Add(new ToolStripSeparator());
            it.Add(Item(update == null ? "Buscar actualizaciones  (v" + Updater.Current.ToString(3) + ")" : "Actualizar a la versión " + update.New.ToString(3),
                false, delegate { if (update != null) Update(); else CheckUpdates(true); }));
            it.Add(Item("Salir", false, Quit));
        }

        static void OpenAfterburner()
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string exe = Path.Combine(pf, "MSI Afterburner", "MSIAfterburner.exe");
            try { Process.Start(exe); }
            catch { MessageBox.Show("No pude abrir MSI Afterburner. Ábrelo desde el menú Inicio.", "Monitor Overlay"); }
        }

        string AutoValue { get { return "\"" + Application.ExecutablePath + "\"" + (Cfg.OpenWithGame ? " --esperar" : ""); } }
        static bool AutoStartAny()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("MonitorOverlay") is string; }
            catch { return false; }
        }
        bool AutoStart()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && string.Equals(k.GetValue("MonitorOverlay") as string, AutoValue, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
        void SetAutoStart(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (on) k.SetValue("MonitorOverlay", AutoValue); else k.DeleteValue("MonitorOverlay", false);
            }
            catch (Exception e) { MessageBox.Show(e.Message, "Monitor Overlay"); }
        }

        public void Quit()
        {
            stop = true; wake.Set(); timer.Stop(); updateTimer.Stop(); Cfg.Save();
            worker.Join(1500); Osd.Release();
            tray.Visible = false; tray.Dispose(); keys.Close();
            ExitThread();
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        public static EventWaitHandle ShowRequest;

        // aparte de Main para que cualquier error de carga se pueda mostrar
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Start(bool wait) { Application.Run(new App(wait)); }

        static string Log(Exception e)
        {
            string file = Path.Combine(Path.GetTempPath(), "MonitorOverlay-error.txt");
            try { File.WriteAllText(file, DateTime.Now + "\r\n" + e); } catch { }
            return file;
        }

        public static bool Testing;

        [STAThread]
        static int Main(string[] args)
        {
#if PRUEBA
            if (args.Length == 2 && args[0] == "--probar") return SelfTest.Run(args[1]);
#endif
            bool first;
            using (var mutex = new Mutex(true, "MonitorOverlay_SingleInstance", out first))
            {
                if (!first && args.Contains("--actualizado"))      // espera a que cierre la version anterior
                    try { first = mutex.WaitOne(15000); } catch (AbandonedMutexException) { first = true; }
                // abrirlo otra vez cuando estaba oculto lo vuelve a mostrar
                ShowRequest = new EventWaitHandle(false, EventResetMode.AutoReset, "MonitorOverlay_Show");
                if (!first) { if (!args.Contains("--esperar")) ShowRequest.Set(); return 0; }
                try { File.Delete(Application.ExecutablePath + ".viejo"); } catch { }
                try { SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object o, ThreadExceptionEventArgs e) { Log(e.Exception); };
                try { Start(args.Contains("--esperar")); }
                catch (Exception e)
                {
                    string file = Log(e);
                    MessageBox.Show("No se pudo iniciar:\n\n" + e.Message + "\n\nDetalle en:\n" + file, "Monitor Overlay",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return 0;
            }
        }
    }

#if PRUEBA
    // ---------- Prueba automatica: MonitorOverlay.exe --probar carpeta ----------
    // No va en el programa publicado: solo se compila para GitHub Actions (compilar.bat prueba).
    // Corre en Windows antes de publicar cada version, con sensores y juego simulados.
    static class SelfTest
    {
        static string dir; static readonly List<string> log = new List<string>();
        static void Ok(bool c, string what) { log.Add((c ? "ok     " : "FALLA  ") + what); if (!c) throw new Exception(what); }
        static void Pump(int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(5); } }

        public static int Run(string folder)
        {
            dir = Path.GetFullPath(folder); Directory.CreateDirectory(dir);
            string result = "OK";
            try { All(); } catch (Exception e) { result = "FALLA\r\n" + e; }
            File.WriteAllText(Path.Combine(dir, "resultado.txt"), result);
            File.WriteAllLines(Path.Combine(dir, "detalle.txt"), log.ToArray());
            return result == "OK" ? 0 : 1;
        }

        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int kind);

        // consumo con un juego corriendo: % de UN nucleo, memoria y objetos graficos que no se liberan
        static void Measure(string name, int seconds, double maxCpu)
        {
            Pump(1500);
            using (var me = Process.GetCurrentProcess())
            {
                GC.Collect(); GC.WaitForPendingFinalizers();
                me.Refresh();
                long mem = me.PrivateMemorySize64; int gdi = GetGuiResources(me.Handle, 0), handles = me.HandleCount;
                TimeSpan cpu = me.TotalProcessorTime; var w = Stopwatch.StartNew();
                while (w.ElapsedMilliseconds < seconds * 1000) { Application.DoEvents(); Thread.Sleep(15); }
                me.Refresh();
                double pct = 100 * (me.TotalProcessorTime - cpu).TotalMilliseconds / w.ElapsedMilliseconds;
                GC.Collect(); GC.WaitForPendingFinalizers(); me.Refresh();
                double grow = (me.PrivateMemorySize64 - mem) / 1048576.0; int gdi2 = GetGuiResources(me.Handle, 0) - gdi, h2 = me.HandleCount - handles;
                string line = string.Format(CultureInfo.InvariantCulture, "{0}: CPU {1:0.0}% de un nucleo ({2:0.00}% del total), memoria {3:0} MB (cambio {4:0.0}), GDI {5:+0;-0;0}, handles {6:+0;-0;0}",
                    name, pct, pct / Environment.ProcessorCount, me.PrivateMemorySize64 / 1048576.0, grow, gdi2, h2);
                File.AppendAllText(Path.Combine(dir, "consumo.txt"), line + "\r\n");
                Ok(pct <= maxCpu, line); Ok(grow < 25 && gdi2 < 15 && h2 < 60, name + ": no acumula recursos");
            }
        }

        static void Text(System.IO.MemoryMappedFiles.MemoryMappedViewAccessor v, int o, string t) { var b = Encoding.Default.GetBytes(t); v.WriteArray(o, b, 0, b.Length); }
        static string Read(System.IO.MemoryMappedFiles.MemoryMappedViewAccessor v, int o, int n)
        {
            var b = new byte[n]; v.ReadArray(o, b, 0, n); int z = Array.IndexOf(b, (byte)0);
            return Encoding.Default.GetString(b, 0, z < 0 ? n : z);
        }

        // lo que ve un usuario que actualiza o al que se le dana el archivo
        static void Profiles()
        {
            AppConfig.Folder = Path.Combine(dir, "perfiles"); Directory.CreateDirectory(AppConfig.Folder);
            // archivo tal como lo guarda la 1.1.0
            File.WriteAllText(AppConfig.FilePath, "<?xml version=\"1.0\"?><AppConfig><ActiveProfile>Drakensang</ActiveProfile><Profiles>"
                + "<Profile><Name>Principal</Name><Panels><PanelConfig><Columns>3</Columns><X>10</X><Metrics><string>@fps</string></Metrics></PanelConfig></Panels></Profile>"
                + "<Profile><Name>Drakensang</Name><Game>dro_client64.exe</Game><Panels><PanelConfig><Columns>2</Columns><X>777</X><FontName>Consolas</FontName><Metrics><string>@fps</string><string>@cpu</string></Metrics></PanelConfig></Panels></Profile>"
                + "</Profiles><Locked>true</Locked><GameMode>0</GameMode><Version>3</Version></AppConfig>");
            Func<AppConfig, bool> intact = delegate(AppConfig x)
            {
                return x.Profiles.Count == 2 && x.ActiveProfile == "Drakensang" && x.Panels[0].X == 777 && x.Panels[0].FontName == "Consolas"
                    && x.Panels[0].Columns == 2 && x.Active.Game == "dro_client64.exe" && x.Find("Principal").Panels[0].X == 10;
            };
            var c = AppConfig.Load(); Ok(intact(c), "perfiles de la 1.1.0"); c.Save(); c.Save();
            Ok(intact(AppConfig.Load()), "perfiles despues de guardar");
            File.WriteAllText(AppConfig.FilePath, "<AppConfig><Prof"); c = AppConfig.Load();
            Ok(intact(c), "archivo danado: recupera los perfiles"); c.Save();
            File.WriteAllText(AppConfig.FilePath, ""); Ok(intact(AppConfig.Load()), "archivo vacio: recupera los perfiles");
            File.Delete(AppConfig.FilePath); Ok(intact(AppConfig.Load()), "archivo borrado: recupera los perfiles");
            // la 1.0.0 guarda sin la seccion de perfiles
            File.WriteAllText(AppConfig.FilePath, "<?xml version=\"1.0\"?><AppConfig><Version>2</Version><Panels><PanelConfig><X>5</X></PanelConfig></Panels></AppConfig>");
            c = AppConfig.Load(); Ok(intact(c), "version antigua: recupera los perfiles"); c.Save();
            using (File.Open(AppConfig.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Ok(intact(AppConfig.Load()), "archivo ocupado: recupera los perfiles");
            Ok(intact(AppConfig.Load()), "perfiles al final");
        }

        // reemplazo real del .exe, con el archivo en uso como cuando la app esta abierta
        static void Install()
        {
            string self = Application.ExecutablePath, pub = Path.Combine(dir, "publicado"), exe = Path.Combine(dir, "app.exe");
            Directory.CreateDirectory(pub); File.Copy(self, Path.Combine(pub, "MonitorOverlay.exe"), true);
            byte[] b = File.ReadAllBytes(self); string sha;
            using (var h = SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(b)).Replace("-", "");
            string old = Updater.Prefix; Updater.Prefix = new Uri(pub + "/").AbsoluteUri;
            try
            {
                File.WriteAllBytes(exe, new byte[] { 1, 2, 3 });
                var u = new Updater();
                Ok(u.Read("{\"tag_name\":\"v99.0.0\",\"assets\":[{\"name\":\"MonitorOverlay.exe\",\"size\":" + b.Length + ",\"digest\":\"sha256:" + sha
                    + "\",\"browser_download_url\":\"" + Updater.Prefix + "MonitorOverlay.exe\"}]}"), "lee la version a instalar");
                using (File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) u.Install(exe);
                Ok(File.ReadAllBytes(exe).SequenceEqual(b) && File.Exists(exe + ".viejo"), "reemplaza el programa");
            }
            finally { Updater.Prefix = old; File.Delete(exe); File.Delete(Path.Combine(pub, "MonitorOverlay.exe")); }
        }

        static void All()
        {
            Program.Testing = true;
            AppConfig.Folder = Path.Combine(dir, "config");
            Application.EnableVisualStyles();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            const int osd = 300000, appE = 9300, slot1 = 200 + osd;
            using (var ab = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew("MAHMSharedMemory", 1 << 20))
            using (var rt = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew("RTSSSharedMemoryV2", 200 + osd * 4 + appE * 4))
            using (var a = ab.CreateViewAccessor())
            using (var r = rt.CreateViewAccessor())
            {
                string[] n = { "GPU temperature", "GPU usage", "Memory usage", "Power", "CPU temperature", "CPU usage", "CPU power", "RAM usage" };
                float[] d = { 42, 35, 1230, 63, 50, 23, 47, 9400 };
                a.Write(0, 0x4D41484D); a.Write(4, 0x20000); a.Write(8, 32); a.Write(12, n.Length); a.Write(16, 1324); a.Write(24, 1); a.Write(28, 1304);
                for (int i = 0; i < n.Length; i++) { int o = 32 + i * 1324; Text(a, o, n[i]); Text(a, o + 520, n[i]); a.Write(o + 1300, d[i]); a.Write(o + 1316, i < 4 ? 0 : -1); }
                int g = 32 + n.Length * 1324; Text(a, g + 520, "NVIDIA GeForce RTX 4060"); a.Write(g + 1300, 8 * 1024 * 1024);

                int e = 200 + osd * 4, pid = Process.GetCurrentProcess().Id;
                r.Write(0, 0x52545353); r.Write(4, 0x20015); r.Write(8, appE); r.Write(12, e); r.Write(16, 4); r.Write(20, osd); r.Write(24, 200); r.Write(28, 4);
                r.Write(e, pid); Text(r, e + 4, "C:\\Juegos\\prueba.exe"); r.Write(e + 264, 4); r.Write(e + 276, 67); r.Write(e + 280, 14600); r.Write(e + 9224, 1920); r.Write(e + 9228, 1080);
                bool playing = true;
                using (var clock = new System.Threading.Timer(delegate { if (playing) { r.Write(e + 268, Environment.TickCount - 1000); r.Write(e + 272, Environment.TickCount); } }, null, 0, 30))
                {
                    Pump(100);
                    var app = new App();
                    Pump(2500);
                    var p = app.Panels[0];
                    Ok(p.Visible, "el panel aparece");
                    Ok(app.Last.Error == null && app.Last.V["cputemp"] == 50 && app.Last.V["cpuw"] == 47, "lee Afterburner");
                    Ok(app.Last.GpuName == "RTX 4060" && Math.Round(app.Last.VramTotalMb) == 8192, "reconoce la GPU");
                    Ok(app.GameSlow != null && Math.Round(app.GameSlow.Fps) == 67 && app.GameSlow.Api == "Direct3D9" && app.GameSlow.W == 1920, "lee RivaTuner");
                    Ok(Metrics.Get("@fps", app.Last, app.GameSlow).Text == "67", "FPS en barras");
                    foreach (var f in new[] { "", "Consolas", "Segoe UI" })
                        for (int style = 0; style < 2; style++)
                        {
                            p.Cfg.FontName = f; p.Cfg.Style = style; p.Cfg.Scale = 2; p.Redraw(); Pump(60);
                            using (var b = p.Render())
                            {
                                Ok(b.Width > 200 && b.Height > 100, "dibuja estilo " + style + " letra '" + f + "'");
                                b.Save(Path.Combine(dir, "panel-" + style + "-" + (f == "" ? "base" : f.Replace(" ", "")) + ".png"), ImageFormat.Png);
                            }
                        }
                    p.Cfg.FontName = ""; p.Cfg.Style = 0; p.Cfg.Scale = 1;
                    p.Cfg.Style = 1; p.Cfg.Columns = 1; int w1, w2, w3, h1, h2;
                    using (var b = p.Render()) { w1 = b.Width; h1 = b.Height; }
                    p.Cfg.Columns = 3; using (var b = p.Render()) { Ok(p.Cfg.Metrics.Count == 6 && b.Width > w1 && Math.Abs(b.Height - (h1 - 10) / 3 - 10) <= 1, "barras en 2 filas de 3"); b.Save(Path.Combine(dir, "panel-2x3.png"), ImageFormat.Png); }
                    Ok(Panel.TableName(6, 2) == "3 filas de 2" && Panel.TableName(6, 3) == "2 filas de 3" && Panel.TableName(6, 6) == "1 fila de 6" && Panel.TableName(7, 3) == "3 filas de 3", "nombres de las tablas");
                    for (int c = 1; c <= 6; c++) { p.Cfg.Columns = c; using (var b = p.Render()) Ok(Math.Abs(b.Height - (10 + 27 * ((6 + c - 1) / c))) <= 1, "tabla de " + c + " columnas"); }
                    int gn; p.SetTable(4); string[] gr = p.Grid(out gn);
                    Ok(gn == 4 && gr.Length == 8 && gr[6] == "" && gr[7] == "", "4x2 con 6 deja 2 casillas libres");
                    string first = gr[0]; p.MoveCell(0, 7); gr = p.Grid(out gn);
                    Ok(gr[0] == "" && gr[7] == first, "mover a una casilla libre");
                    string b1 = gr[1], b2 = gr[2]; p.MoveCell(1, 2); gr = p.Grid(out gn);
                    Ok(gr[1] == b2 && gr[2] == b1, "intercambiar dos barras");
                    p.Arranging = true; using (var b = p.Render()) b.Save(Path.Combine(dir, "panel-mover.png"), ImageFormat.Png); p.Arranging = false;
                    Ok(p.CellAt(new Point(3, 8)) == 0 && p.CellAt(new Point(3, 45)) == 4, "encuentra la casilla bajo el mouse");
                    app.Cfg.Save(); Ok(AppConfig.Load().Panels[0].Cells.SequenceEqual(gr), "las posiciones se guardan");
                    p.Cfg.Metrics.Add("@ram"); gr = p.Grid(out gn); Ok(gr[0] == "@ram" && gr.Length == 8, "un sensor nuevo ocupa la casilla libre");
                    p.Cfg.Metrics.Remove("@ram"); gr = p.Grid(out gn); Ok(gr[0] == "" && gr.Count(x => x != "") == 6, "quitar un sensor libera su casilla");
                    p.AddRow(); Ok(p.Grid(out gn).Length == 12 && p.HasEmptyRow, "agregar fila"); p.RemoveEmptyRows(); Ok(p.Grid(out gn).Length == 8, "quitar filas vacias");
                    p.SetTable(6); Ok(p.Cfg.Horizontal && p.Cfg.Metrics.Count == 6 && p.Cfg.Metrics[0] == b2 && p.Cfg.Metrics[5] == first, "otra tabla conserva el orden");
                    p.Cfg.Horizontal = false;
                    p.Cfg.Columns = 2; using (var b = p.Render()) { w2 = b.Width; h2 = b.Height; }
                    Ok(w2 > w1 && h2 < h1, "barras en 2 columnas");
                    p.SetWidth("col1", 90); using (var b = p.Render()) { w3 = b.Width; b.Save(Path.Combine(dir, "panel-2-columnas.png"), ImageFormat.Png); }
                    Ok(w3 < w2 && p.EdgeAt(w3 - 1) == 1 && p.EdgeAt(w3 / 4) == -1, "cada columna con su ancho");
                    p.Cfg.Horizontal = true; using (var b = p.Render()) w1 = b.Width;
                    p.SetWidth("@cpu", 260); using (var b = p.Render()) { w2 = b.Width; b.Save(Path.Combine(dir, "panel-horizontal.png"), ImageFormat.Png); }
                    Ok(w2 > w1 + 80, "en horizontal cada barra con su ancho");
                    app.Cfg.Save(); Ok(AppConfig.Load().Panels[0].Widths.Count == 2, "los anchos se guardan");
                    p.Cfg.Horizontal = false;
                    app.ShowPanelMenu(p); Pump(400); app.CloseMenu(); p.Cfg.Style = 0;
                    using (var fp = new FontPicker("Consolas", true)) { fp.Show(); Pump(300); Ok(fp.FontFace == "Consolas", "elegir letra"); }
                    p.Cfg.Style = 1; p.Cfg.Columns = 3; app.SetGameMode(1); Measure("Barras", 12, 8);
                    p.Cfg.Style = 0; Measure("RivaTuner con grafico", 12, 12);
                    p.Cfg.Scale = 2.5f; p.Cfg.FontName = "Consolas"; Measure("RivaTuner grande, otra letra", 12, 20);
                    p.Cfg.Scale = 1; p.Cfg.FontName = "";
                    app.SetGameMode(2); Pump(1500);
                    Ok(Read(r, slot1 + 256, 256) == "MonitorOverlay" && Read(r, slot1 + 512, 4096).Contains("RTX 4060"), "escribe en RivaTuner");
                    app.SetGameMode(1); Pump(1500);
                    Ok(Read(r, slot1 + 256, 256) == "" && p.Visible, "vuelve al panel propio");
                    Ok(app.GameSlow.Exe == "prueba.exe", "reconoce el .exe del juego");
                    p = app.Panels[0]; p.Cfg.X = 111; p.Cfg.Style = 0; p.Cfg.FontName = ""; app.Cfg.Save();
                    app.NewProfile("Otro"); Pump(200);
                    var q = app.Panels[0]; Ok(q != p && q.Cfg.X == 111, "el perfil nuevo copia lo actual");
                    q.Cfg.X = 222; q.Cfg.Style = 1; q.Cfg.FontName = "Consolas"; app.SetGameMode(1); app.Cfg.Save();
                    app.UseProfile(app.Cfg.Find("Principal")); Pump(200);
                    Ok(app.Panels[0].Cfg.X == 111 && app.Panels[0].Cfg.Style == 0, "cada perfil guarda lo suyo");
                    app.UseProfile(app.Cfg.Find("otro")); Pump(200);
                    Ok(app.Panels.Count == 1 && app.Panels[0].Cfg.X == 222 && app.Panels[0].Cfg.FontName == "Consolas" && app.Panels[0].Visible, "vuelve al otro perfil");
                    var saved = AppConfig.Load();
                    Ok(saved.ActiveProfile == "Otro" && saved.Panels[0].X == 222 && saved.Find("Principal").Panels[0].X == 111, "los perfiles quedan guardados");
                    app.LinkGame(app.Cfg.Find("Principal"), "prueba.exe");
                    var psi = new ProcessStartInfo("ping", "-n 30 127.0.0.1"); psi.UseShellExecute = false; psi.CreateNoWindow = true;
                    var game = Process.Start(psi);       // hace de juego abierto
                    var gi = new GameInfo(); gi.Pid = game.Id; gi.Exe = "PRUEBA.EXE";
                    Ok(app.AutoProfile(gi) && app.Cfg.ActiveProfile == "Principal", "el juego activa su perfil");
                    Pump(2500); Ok(app.Cfg.ActiveProfile == "Principal", "el perfil sigue mientras el juego esta abierto");
                    game.Kill(); game.WaitForExit(5000);
                    Pump(2500); Ok(app.Cfg.ActiveProfile == "Otro", "al cerrar el juego vuelve el perfil anterior");
                    app.DeleteProfile(app.Cfg.Find("Principal")); Ok(AppConfig.Load().Profiles.Count == 1, "elimina un perfil");
                    using (var nb = new NameBox("Prueba", "Perfil 2", delegate { return null; })) { nb.Show(); Pump(200); Ok(nb.Value == "Perfil 2", "ventana de nombre"); }
                    p = app.Panels[0];
                    playing = false; Pump(4500);
                    Ok(app.GameSlow == null && p.Visible, "sigue funcionando sin juego");
                    app.Cfg.Save(); Ok(AppConfig.Load().GameMode == 1, "guarda la configuracion");

                    // cerrar el juego: sin vincular se oculta, vinculado se cierra
                    Func<int> openGame = delegate { using (var x = Process.Start(psi)) return x.Id; };
                    Action<int> kill = delegate(int id) { using (var x = Process.GetProcessById(id)) { x.Kill(); x.WaitForExit(5000); } };
                    app.Cfg.Active.Game = ""; app.Cfg.Active.OnClose = 0;
                    int one = openGame(); app.Playing(one, "ping.exe", 20); Pump(1500); kill(one); Pump(7000);
                    Ok(!app.Hidden && !app.Closed, "un programa abierto un momento no lo oculta");
                    one = openGame(); int two = openGame(); app.Playing(one, "ping.exe", 500); Pump(1500); Ok(!app.Hidden, "con el juego abierto sigue a la vista");
                    kill(one); Pump(7000); Ok(!app.Hidden, "con otra ventana del juego abierta sigue a la vista");
                    kill(two); Pump(7000); Ok(app.Hidden && !app.Panels[0].Visible && !app.Closed, "sin vincular: se oculta al cerrar el juego");
                    app.ToggleHidden(); Ok(app.Panels[0].Visible, "se puede volver a mostrar");
                    app.Cfg.Active.OnClose = 3; one = openGame(); app.Playing(one, "ping.exe", 500); Pump(1500); kill(one); Pump(7000);
                    Ok(!app.Hidden && !app.Closed, "opcion: dejarlo a la vista");
                    app.Cfg.Active.OnClose = 0; string usual = app.Cfg.ActiveProfile;
                    app.LinkGame(app.Cfg.Add("Juego"), "ping.exe"); one = openGame();
                    gi.Pid = one; gi.Exe = "ping.exe"; Ok(app.AutoProfile(gi) && app.Cfg.ActiveProfile == "Juego", "entra con el perfil vinculado");
                    app.Cfg.OpenWithGame = true;
                    app.Playing(one, "ping.exe", 1); Pump(1500); kill(one); Pump(8000);
                    Ok(app.Waiting && !app.Closed && !app.Panels[0].Visible && app.Cfg.ActiveProfile == usual, "junto con el juego: al cerrarlo queda esperando");
                    Measure("Esperando el juego", 12, 4);
                    one = openGame(); Pump(4000);
                    Ok(!app.Waiting && app.Panels[0].Visible && app.Cfg.ActiveProfile == "Juego", "junto con el juego: aparece al abrirse el proceso");
                    kill(one); Pump(8000); Ok(app.Waiting, "junto con el juego: vuelve a esperar");
                    app.ToggleHidden(); Pump(200); Ok(!app.Waiting && app.Panels[0].Visible, "se puede mostrar a mano mientras espera");
                    app.Cfg.OpenWithGame = false; one = openGame(); gi.Pid = one; app.AutoProfile(gi);
                    app.Playing(one, "ping.exe", 1); Pump(1500); kill(one); Pump(8000);
                    Ok(app.Closed, "vinculado: se cierra con el juego");
                    var after = AppConfig.Load(); Ok(after.Profiles.Count == 2 && after.ActiveProfile == usual, "al cerrarse conserva los perfiles");
                    if (!app.Closed) app.Quit();
                    Pump(200);
                }
            }
            Profiles();
            Install();
            var u = new Updater();
            var bytes = new byte[] { (byte)'M', (byte)'Z', 1, 2, 3 };
            string hash; using (var h = SHA256.Create()) hash = BitConverter.ToString(h.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            string json = "{\"tag_name\":\"v99.1.0\",\"body\":\"Notas\",\"assets\":[{\"name\":\"MonitorOverlay.exe\",\"size\":5,\"digest\":\"sha256:" + hash
                + "\",\"browser_download_url\":\"" + Updater.Prefix + "v99.1.0/MonitorOverlay.exe\"}]}";
            Ok(u.Read(json) && u.New.ToString(3) == "99.1.0", "detecta una version nueva");
            Ok(!new Updater().Read(json.Replace("v99.1.0\",\"body", "v" + Updater.Current.ToString(3) + "\",\"body")), "no se actualiza a la misma version");
            Ok(!new Updater().Read(json.Replace(Updater.Prefix, "https://otro.example/")), "ignora descargas de otro sitio");
            u.Verify(bytes); bytes[4] = 9;
            bool rejected = false; try { u.Verify(bytes); } catch { rejected = true; }
            Ok(rejected, "rechaza una descarga alterada");
        }
    }
#endif
}
