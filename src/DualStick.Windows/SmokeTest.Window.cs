using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

public static partial class SmokeTest
{
    private static void CheckRailDragging(MainWindow window, ControllerHost host)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var dpi = VisualTreeHelper.GetDpi(window);
        Require(GetCursorPos(out var original), "Cannot locate pointer for slider check");
        try
        {
            foreach (var slider in new[] { window.EngageSlider, window.ReleaseSlider, window.AngleSlider, window.HudOpacitySlider })
            {
                var track = (System.Windows.Controls.Primitives.Track)slider.Template.FindName("PART_Track", slider);
                void Pointer(double fraction, uint message, int buttons)
                {
                    var screen = slider.PointToScreen(new Point(slider.ActualWidth * fraction, slider.ActualHeight / 2));
                    Require(SetCursorPos((int)screen.X, (int)screen.Y), "Cannot position pointer for slider check");
                    var pt = window.PointFromScreen(screen);
                    int xy = ((int)Math.Round(pt.X * dpi.DpiScaleX) & 0xffff) | ((int)Math.Round(pt.Y * dpi.DpiScaleY) << 16);
                    SendWindowMessage(hwnd, message, buttons, xy);
                }
                bool isOpacity = slider == window.HudOpacitySlider;
                double before = slider.Value, range = slider.Maximum - slider.Minimum;
                void CheckThumbAtPointer(string stage)
                {
                    window.UpdateLayout();
                    Require(GetCursorPos(out var cursor), "Cannot read pointer after slider gesture");
                    var thumb = track.Thumb;
                    double center = thumb.PointToScreen(new Point(thumb.ActualWidth / 2, thumb.ActualHeight / 2)).X;
                    double tickPixels = (track.ActualWidth - thumb.ActualWidth) * dpi.DpiScaleX * slider.TickFrequency / range;
                    double error = Math.Abs(center - cursor.X);
                    Require(error <= 1 + tickPixels / 2, $"{slider.Name}: {stage}, thumb {center:F1}, cursor {cursor}, error {error:F1}px");
                }
                Pointer(.18, 0x0200, 0);
                Pointer(.18, 0x0201, 1);
                Pointer(.18, 0x0202, 0);
                CheckThumbAtPointer("quick click");
                if (isOpacity) slider.Value = before;
                else window.CalibrationUndo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Pointer(.78, 0x0200, 0);
                Pointer(.78, 0x0201, 1);
                // Input can arrive several times between WPF arrange passes, even at a stationary pointer.
                Pointer(.78, 0x0200, 1);
                CheckThumbAtPointer("press and stationary move");
                Require(slider.IsMouseCaptureWithin && slider.Value > slider.Minimum + .70 * range,
                    $"{slider.Name}: rail press value={slider.Value}, captured={Mouse.Captured}, hit={Mouse.DirectlyOver}, pointer={Mouse.GetPosition(slider)}, width={slider.ActualWidth}");
                Pointer(.34, 0x0200, 1);
                Pointer(.38, 0x0200, 1);
                Pointer(.34, 0x0200, 1);
                CheckThumbAtPointer("drag reversal before render");
                Require(Math.Abs((slider.Value - slider.Minimum) / range - .34) < .07, slider.Name + ": held drag");
                Pointer(-.08, 0x0200, 1);
                Require(slider.Value == slider.Minimum, slider.Name + ": outside rail");
                Pointer(.65, 0x0200, 1);
                if (isOpacity)
                    Require(Math.Abs(window.Hud.Opacity - slider.Value / 100) < .00001 && host.DisplayProfile.Hud.Opacity == before / 100,
                        "Opacity should preview during drag");
                Pointer(.65, 0x0202, 0);
                CheckThumbAtPointer("release before render");
                var released = slider.Value;
                Pointer(.18, 0x0200, 0);
                Require(!slider.IsMouseCaptureWithin && slider.Value == released && Math.Abs((released - slider.Minimum) / range - .65) < .07,
                    slider.Name + ": release did not end drag");
                if (isOpacity)
                {
                    Require(ProfileStore.Load(host.ProfilePath).Hud.Opacity == released / 100, "Released opacity not saved");
                    slider.Value = before;
                }
                else
                {
                    window.CalibrationUndo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Require(slider.Value == before && !window.CalibrationUndo.IsEnabled, slider.Name + ": gesture was not one undo");
                }
            }
        }
        finally
        {
            if (Mouse.Captured is RailSlider captured) captured.ReleaseMouseCapture();
            SetCursorPos(original.X, original.Y);
        }
    }

    private static void CheckTitleBar(string directory)
    {
        var host = new ControllerHost(Path.Combine(directory, "titlebar-test.json"));
        var window = new MainWindow(host);
        host.SetHudVisible(false);
        void Settle() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        try
        {
            window.Topmost = true;
            window.Show(); window.Activate(); Settle();
            var root = (FrameworkElement)window.Content;
            void CheckScale()
            {
                window.UpdateLayout();
                var surface=window.DesignSurface;
                var box=new Rect(surface.TranslatePoint(new Point(),root),surface.TranslatePoint(new Point(640,423),root));
                double scale=Math.Min(root.ActualWidth/640,root.ActualHeight/423);
                Require(surface.RenderSize==new Size(640,423) && Math.Abs(box.Width-640*scale)<1
                    && Math.Abs(box.Height-423*scale)<1
                    && Math.Abs(box.Left*2+box.Width-root.ActualWidth)<1.5 && Math.Abs(box.Top*2+box.Height-root.ActualHeight)<1.5,
                    $"Unexpected proportional layout: viewport={root.RenderSize} content={box}");
            }
            CheckNativeSizing(window);
            double Left(FrameworkElement e) => e.TranslatePoint(new Point(), root).X;
            Point[] Anchors() => new FrameworkElement[] {window.BrandIcon, window.BrandName, window.DiagnosticTab, window.LayoutTab, window.DetailsTab,
                window.UsbStatus, window.InputToggleButton, window.MinimizeButton, window.MaximizeButton, window.CloseButton}
                .Select(e => e.TranslatePoint(new Point(), root)).ToArray();
            foreach (double width in new[] { 900d, window.MinWidth })
            {
                window.Width=width; window.Height=width*423/640; window.UpdateLayout(); Settle();
                CheckScale();
                var original=Anchors();
                var scale=Math.Min(root.ActualWidth/640,root.ActualHeight/423);
                var left=window.DesignSurface.TranslatePoint(new Point(),root).X;
                double[] expected = [16, 40, 146, 220, 298, 454, 480, 536, 570, 604];
                Require(window.BrandName.Text == "DualStickInput"
                    && original.Select(p => p.X).Zip(expected).All(pair => Math.Abs(pair.First-left-pair.Second*scale)<.01)
                    && Math.Abs(640*scale+left-Left(window.CloseButton)-(window.CloseButton.ActualWidth+8)*scale)<.01
                    && Left(window.DetailsTab)+window.DetailsTab.ActualWidth*scale<=Left(window.UsbStatus),
                    $"Unexpected title bar positions at width {root.ActualWidth}: {string.Join(", ", original.Select(p => p.X))}");
                foreach (double fraction in new[] { .05, .5, .95 })
                foreach (var tab in new[] { window.LayoutTab, window.DetailsTab, window.DiagnosticTab })
                {
                    ClickTitleTab(window, tab, fraction);
                    Require(original.SequenceEqual(Anchors()), "Switching pages moved the title bar");
                }
                if (width > window.MinWidth)
                {
                    void CheckPopupWidth(FrameworkElement element)
                    {
                        var start = element.PointToScreen(new Point());
                        var end = element.PointToScreen(new Point(element.ActualWidth, 0));
                        var expectedWidth = element.ActualWidth * scale * VisualTreeHelper.GetDpi(window).DpiScaleX;
                        Require(element.IsVisible && Math.Abs(end.X - start.X - expectedWidth) < 2,
                            $"Unexpected popup scale for {element.Name}: {end.X-start.X} vs {expectedWidth}");
                    }
                    window.LayoutTab.IsSelected = true;
                    Settle();
                    window.LayoutMenuButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Settle();
                    CheckPopupWidth(window.LoadPresetButton);
                    window.LayoutMenuButton.ContextMenu!.IsOpen = false;
                    ClickPhysicalButton(window.VisualEditor, "A");
                    var picker = window.VisualEditor.AssignmentPicker;
                    picker.IsDropDownOpen = true;
                    Settle();
                    CheckPopupWidth(AssignmentSearch.GetPanel(picker)!.Query);
                    picker.IsDropDownOpen = false;
                    window.DiagnosticTab.IsSelected = true;
                    Settle();
                }
                foreach (bool connected in new[] { true,false })
                {
                    var frame=new InputFrame(0,0,0,0,new HashSet<string>(),connected);
                    host.ProcessSample(new(frame,"Synthetic controller","",1),()=>default,1);
                    host.SetHudVisible(connected); host.ToggleInput(); window.Refresh(); window.UpdateLayout(); Settle();
                    Require(window.DetailsHudCheck.IsChecked==connected && Equals(window.InputToggleButton.DataContext,host.Snapshot.Running)
                        && Equals(window.UsbStatus.ToolTip,connected?"USB接続中":"USB未接続")
                        && Equals(window.InputToggleButton.ToolTip,host.Snapshot.Running?"入力はオン · クリックでオフ":"入力はオフ · クリックでオン")
                        && window.UsbGlyph.HasAnimatedProperties==(!connected && SystemParameters.ClientAreaAnimation)
                        && original.SequenceEqual(Anchors()), $"Title bar on connected={connected}: HUD={window.DetailsHudCheck.IsChecked}, input={window.InputToggleButton.DataContext}/{host.Snapshot.Running}, USB={window.UsbStatus.ToolTip}, animated={window.UsbGlyph.HasAnimatedProperties}/{SystemParameters.ClientAreaAnimation}, fixed={original.SequenceEqual(Anchors())}");
                    if (width == window.MinWidth)
                    {
                        CheckHeaderHover(window, window.UsbStatus);
                        CheckHeaderHover(window, window.InputToggleButton);
                    }
                }
            }
            for (int i = 0; i < 2; i++)
            {
                bool wasRunning = host.Snapshot.Running;
                var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(window.InputToggleButton);
                ((System.Windows.Automation.Provider.IInvokeProvider)peer).Invoke(); Settle();
                Require(host.Snapshot.Running != wasRunning && Equals(window.InputToggleButton.DataContext,host.Snapshot.Running),
                    "Activating the power icon did not toggle input");
                Capture(window,Path.Combine(directory,host.Snapshot.Running ? "input-power-on.png" : "input-power-off.png"));
            }
            Capture(window,Path.Combine(directory,"integrated-titlebar.png"));
            var maxCenter=window.MaximizeButton.PointToScreen(new Point(window.MaximizeButton.ActualWidth/2,window.MaximizeButton.ActualHeight/2));
            nint maxPoint=((int)maxCenter.X & 0xffff) | ((int)maxCenter.Y << 16);
            Require(SendWindowMessage(new WindowInteropHelper(window).Handle,0x84,0,maxPoint)==9,
                "Windows could not identify the maximize button for Snap Layouts");
            void Caption(Button button, WindowState state)
            {
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle();
                Require(window.WindowState==state,"Caption command failed: "+button.Name);
            }
            void ClickMaximize(WindowState expected)
            {
                var button = window.MaximizeButton;
                var center = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                var target = new System.Drawing.Point((int)Math.Round(center.X), (int)Math.Round(center.Y));
                var hwnd = new WindowInteropHelper(window).Handle;
                window.Activate();
                Settle();
                Require(GetCursorPos(out var previous), "Cannot read pointer for maximize test");
                try
                {
                    Require(SetCursorPos(target.X, target.Y), "Cannot position pointer for maximize test");
                    Settle();
                    var hitWindow = WindowFromPoint(target);
                    Require(Native.GetAncestor(hitWindow, 2) == hwnd,
                        $"Maximize test window {hwnd:X} is obscured at {target} by {hitWindow:X} (foreground {Native.GetForegroundWindow():X})");
                    MouseEvent(2, 0, 0, 0, 0);
                    MouseEvent(4, 0, 0, 0, 0);
                    var deadline = DateTime.UtcNow.AddSeconds(2);
                    do { Settle(); System.Threading.Thread.Sleep(10); }
                    while (window.WindowState != expected && DateTime.UtcNow < deadline);
                    Require(window.WindowState == expected, $"Pointer click failed to set window state to {expected}");
                }
                finally { SetCursorPos(previous.X, previous.Y); }
            }
            ClickMaximize(WindowState.Maximized);
            CheckScale();
            Capture(window,Path.Combine(directory,"maximized-proportional.png"));
            ClickMaximize(WindowState.Normal);
            CheckScale();
            Caption(window.MinimizeButton,WindowState.Minimized);
            SystemCommands.RestoreWindow(window); Settle();
            window.CloseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle();
            Require(!window.IsVisible && host.ExitRequested,"Caption close did not shut down");
        }
        finally { if (window.IsVisible) window.Close(); }
    }

    private static void CheckNativeSizing(MainWindow window)
    {
        var dpi=VisualTreeHelper.GetDpi(window);
        double minWidth=640*dpi.DpiScaleX, minHeight=423*dpi.DpiScaleY;
        var hwnd=new WindowInteropHelper(window).Handle;
        var data=Marshal.AllocHGlobal(Marshal.SizeOf<Native.WindowRect>());
        try
        {
            foreach (int edge in Enumerable.Range(1,8))
            foreach (double factor in new[]{.75,1.4})
            {
                var before=new Native.WindowRect { Left=-200, Top=20, Right=-200+(int)(minWidth*factor), Bottom=20+(int)(minHeight*factor*.92) };
                Marshal.StructureToPtr(before,data,false);
                Require(SendWindowMessage(hwnd,0x0214,edge,data)==1,"Windows sizing message not handled");
                var after=Marshal.PtrToStructure<Native.WindowRect>(data);
                int width=after.Right-after.Left,height=after.Bottom-after.Top;
                Require(Math.Abs(width*minHeight/minWidth-height)<=1 && width>=Math.Round(minWidth) && height>=Math.Round(minHeight)
                    && (edge is 1 or 4 or 7 ? before.Right==after.Right : before.Left==after.Left)
                    && (edge is 3 or 4 or 5 ? before.Bottom==after.Bottom : before.Top==after.Top)
                    && (factor<1 ? width==Math.Round(minWidth) : edge is 1 or 2 ? width==before.Right-before.Left :
                        edge is 3 or 6 ? height==before.Bottom-before.Top : width>minWidth),
                    $"Invalid resize at edge {edge}: {width}×{height}");
            }
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    private static void CheckHeaderHover(MainWindow window, FrameworkElement control)
    {
        bool opened = false;
        void OnOpening(object sender, ToolTipEventArgs e) => opened = true;
        var screen = control.PointToScreen(new Point(control.ActualWidth / 2, control.ActualHeight / 2));
        Require(GetCursorPos(out var previous), "Cannot locate the pointer");
        control.ToolTipOpening += OnOpening;
        try
        {
            // Enter the control from a known point, even if the previous test left the pointer on it.
            window.Activate();
            var start = window.BrandName.PointToScreen(new Point(1, 1));
            Require(SetCursorPos((int)start.X, (int)start.Y), "Cannot position the pointer before hover");
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Require(SetCursorPos((int)screen.X, (int)screen.Y), "Cannot hover " + control.Name);
            var deadline = DateTime.UtcNow.AddMilliseconds(ToolTipService.GetInitialShowDelay(control) + 1500);
            while (!opened && DateTime.UtcNow < deadline)
            {
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                System.Threading.Thread.Sleep(15);
            }
            Require(opened && control.IsMouseOver, "Tooltip did not open on hover: " + control.Name);
        }
        finally
        {
            control.ToolTipOpening -= OnOpening;
            SetCursorPos(previous.X, previous.Y);
        }
    }

    private static void ClickTitleTab(MainWindow window, TabItem control, double fraction)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var point = new Point(control.ActualWidth * fraction, control.ActualHeight / 2);
        var screen = control.PointToScreen(point);
        static nint Pack(Point p) => ((int)Math.Round(p.X) & 0xffff) | ((int)Math.Round(p.Y) << 16);
        var hit = SendWindowMessage(hwnd, 0x84, 0, Pack(screen));
        Require(hit == 1, $"{control.Name} at {fraction:P0} returned native hit {hit}; expected HTCLIENT");
        Require(GetCursorPos(out var original), "Could not read cursor for title tab test");
        try
        {
            Require(SetCursorPos((int)Math.Round(screen.X), (int)Math.Round(screen.Y)), "Could not place cursor on tab");
            var hoverDeadline = DateTime.UtcNow.AddSeconds(2);
            do
            {
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                if (control.IsMouseOver) break;
                System.Threading.Thread.Sleep(10);
            } while (DateTime.UtcNow < hoverDeadline);
            Require(control.IsMouseOver, $"Pointer did not reach {control.Name} at {fraction:P0}");
            var client = PresentationSource.FromVisual(window)!.CompositionTarget.TransformToDevice.Transform(window.PointFromScreen(screen));
            var xy = Pack(client);
            SendWindowMessage(hwnd, 0x0200, 0, xy);
            SendWindowMessage(hwnd, 0x0201, 1, xy);
            SendWindowMessage(hwnd, 0x0202, 0, xy);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            Require(control.IsSelected, $"Click did not select {control.Name} at {fraction:P0}");
        }
        finally { SetCursorPos(original.X, original.Y); }
    }
}
