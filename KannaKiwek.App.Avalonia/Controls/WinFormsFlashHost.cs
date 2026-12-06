using Avalonia.Controls;
using Avalonia.Platform;
using System;
using System.Runtime.InteropServices;

namespace Skua.App.Avalonia.Controls;

#if IS_WINDOWS
using WinForms = System.Windows.Forms;
public class WinFormsFlashHost : NativeControlHost
{
    private delegate IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, nuint uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, nuint uIdSubclass);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool ValidateRect(IntPtr hWnd, IntPtr lpRect);

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    private const uint WM_PAINT = 0x000F;
    private const uint WM_ERASEBKGND = 0x0014;
    private const uint RDW_INVALIDATE = 0x0001;
    private const uint RDW_ERASE = 0x0004;
    private const uint RDW_UPDATENOW = 0x0100;
    private const uint RDW_ALLCHILDREN = 0x0080;
    private const nuint GhostSubclassId = 0x4B534756; // 'KSGV'

    private WinForms.Panel? _panel;
    private WinForms.Control? _child;
    private SubclassProc? _ghostSubclassDelegate;
    private IntPtr _subclassedPanelHwnd;
    private IntPtr _subclassedChildHwnd;
    private volatile bool _suppressPaint;

    public void SetChild(WinForms.Control child)
    {
        if (_child != null)
            _child.HandleCreated -= OnChildHandleCreated;

        _child = child;
        _child.HandleCreated += OnChildHandleCreated;

        if (_panel is null)
            return;

        AttachChildToPanel();
    }

    public void SetScaleMode(bool isExactFit = false)
    {
        ApplyScaleMode();
    }

    public void SetGhostRenderSuppressed(bool suppress)
    {
        if (_suppressPaint == suppress)
            return;

        _suppressPaint = suppress;
        if (!suppress)
        {
            uint flags = RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW;
            if (_panel != null && _panel.IsHandleCreated)
                RedrawWindow(_panel.Handle, IntPtr.Zero, IntPtr.Zero, flags);
            if (_child != null && _child.IsHandleCreated)
                RedrawWindow(_child.Handle, IntPtr.Zero, IntPtr.Zero, flags);
        }
    }

    private void OnChildHandleCreated(object? sender, EventArgs e)
    {
        if (_child != null && _child.IsHandleCreated)
            EnsureSubclassed(_child.Handle, ref _subclassedChildHwnd);
    }

    private void EnsureSubclassed(IntPtr hwnd, ref IntPtr trackedHwnd)
    {
        if (hwnd == IntPtr.Zero)
            return;

        _ghostSubclassDelegate ??= GhostSubclassProc;
        if (trackedHwnd == hwnd)
            return;

        if (trackedHwnd != IntPtr.Zero)
        {
            try { RemoveWindowSubclass(trackedHwnd, _ghostSubclassDelegate, GhostSubclassId); } catch { }
            trackedHwnd = IntPtr.Zero;
        }

        if (SetWindowSubclass(hwnd, _ghostSubclassDelegate, GhostSubclassId, IntPtr.Zero))
            trackedHwnd = hwnd;
    }

    private void RemoveSubclasses()
    {
        if (_ghostSubclassDelegate is null)
            return;

        if (_subclassedChildHwnd != IntPtr.Zero)
        {
            try { RemoveWindowSubclass(_subclassedChildHwnd, _ghostSubclassDelegate, GhostSubclassId); } catch { }
            _subclassedChildHwnd = IntPtr.Zero;
        }

        if (_subclassedPanelHwnd != IntPtr.Zero)
        {
            try { RemoveWindowSubclass(_subclassedPanelHwnd, _ghostSubclassDelegate, GhostSubclassId); } catch { }
            _subclassedPanelHwnd = IntPtr.Zero;
        }
    }

    private IntPtr GhostSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, IntPtr dwRefData)
    {
        if (_suppressPaint)
        {
            if (uMsg == WM_PAINT)
            {
                ValidateRect(hWnd, IntPtr.Zero);
                return IntPtr.Zero;
            }

            if (uMsg == WM_ERASEBKGND)
                return new IntPtr(1);
        }

        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private void ApplyScaleMode()
    {
        if (_child is AxShockwaveFlashObjects.AxShockwaveFlash flash)
        {
            try
            {
                flash.ScaleMode = 0;
                flash.CtlScale = "ShowAll";
            }
            catch { }
        }
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _panel = new WinForms.Panel
        {
            Dock = WinForms.DockStyle.Fill,
            BackColor = System.Drawing.Color.FromArgb(20, 20, 20)
        };

        _panel.Resize += (s, e) => ApplyScaleMode();
        EnsureSubclassed(_panel.Handle, ref _subclassedPanelHwnd);

        if (_child is not null)
            AttachChildToPanel();

        return new PlatformHandle(_panel.Handle, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        RemoveSubclasses();
        if (_child != null)
            _child.HandleCreated -= OnChildHandleCreated;

        if (_panel is not null)
        {
            _panel.Controls.Clear();
            _panel.Dispose();
            _panel = null;
        }
    }

    private void AttachChildToPanel()
    {
        if (_panel is null || _child is null)
            return;

        if (_child.Parent is not null && _child.Parent != _panel)
            _child.Parent.Controls.Remove(_child);

        _child.Dock = WinForms.DockStyle.Fill;
        _panel.Controls.Clear();
        _panel.Controls.Add(_child);
        if (_child.IsHandleCreated)
            EnsureSubclassed(_child.Handle, ref _subclassedChildHwnd);
        ApplyScaleMode();
    }
}
#else
public class WinFormsFlashHost : NativeControlHost
{
    public void SetGhostRenderSuppressed(bool suppress) { }
}
#endif
