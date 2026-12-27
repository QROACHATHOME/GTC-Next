using System.Runtime.InteropServices;
using SkiaSharp;

namespace ThemeStudio.Engine;

/// <summary>Hidden-window OpenGL context for Skia. Must be created, used and disposed on one thread.</summary>
public sealed class GlContext : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct PFD { public ushort nSize, nVersion; public uint dwFlags; public byte iPixelType, cColorBits, a, b, c, d, e, f, cAlphaBits, g, h, i, j, k, l, cDepthBits, cStencilBits, m, n, o; public uint p, q, r; }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32")] static extern int ChoosePixelFormat(IntPtr dc, ref PFD p);
    [DllImport("gdi32")] static extern bool SetPixelFormat(IntPtr dc, int f, ref PFD p);
    [DllImport("opengl32")] static extern IntPtr wglCreateContext(IntPtr dc);
    [DllImport("opengl32")] static extern bool wglMakeCurrent(IntPtr dc, IntPtr rc);
    [DllImport("opengl32")] static extern bool wglDeleteContext(IntPtr rc);

    IntPtr _wnd, _dc, _rc;
    public GRContext? Gr { get; private set; }

    /// <summary>Returns null when no usable GPU driver is present; the renderer then draws on the CPU.</summary>
    public static GlContext? TryCreate()
    {
        var g = new GlContext();
        try
        {
            g._wnd = CreateWindowExW(0, "STATIC", "ThemeStudioGL", 0x80000000, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            g._dc = GetDC(g._wnd);
            var p = new PFD { nSize = (ushort)Marshal.SizeOf<PFD>(), nVersion = 1, dwFlags = 0x4 | 0x20 | 0x1, cColorBits = 32, cAlphaBits = 8, cStencilBits = 8 };
            int f = ChoosePixelFormat(g._dc, ref p);
            if (f == 0 || !SetPixelFormat(g._dc, f, ref p)) throw new Exception("pixel format");
            g._rc = wglCreateContext(g._dc);
            if (g._rc == IntPtr.Zero || !wglMakeCurrent(g._dc, g._rc)) throw new Exception("context");
            using var gi = GRGlInterface.Create();
            g.Gr = gi == null ? null : GRContext.CreateGl(gi);
            if (g.Gr == null) throw new Exception("skia gl");
            g.Gr.SetResourceCacheLimit(768L * 1024 * 1024);
            return g;
        }
        catch { g.Dispose(); return null; }
    }
    public void Dispose()
    {
        Gr?.Dispose(); Gr = null;
        if (_rc != IntPtr.Zero) { wglMakeCurrent(IntPtr.Zero, IntPtr.Zero); wglDeleteContext(_rc); _rc = IntPtr.Zero; }
        if (_dc != IntPtr.Zero) { ReleaseDC(_wnd, _dc); _dc = IntPtr.Zero; }
        if (_wnd != IntPtr.Zero) { DestroyWindow(_wnd); _wnd = IntPtr.Zero; }
    }
}
