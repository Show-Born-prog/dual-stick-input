using System.Windows;

namespace DualStick.Windows;

public partial class MainWindow
{
    public static readonly DependencyProperty SystemNoticeProperty =
        DependencyProperty.Register(nameof(SystemNotice), typeof(string), typeof(MainWindow), new PropertyMetadata(""));
    public string SystemNotice => (string)GetValue(SystemNoticeProperty);
    public static readonly DependencyProperty SystemNoticeIsErrorProperty =
        DependencyProperty.Register(nameof(SystemNoticeIsError), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));
    public bool SystemNoticeIsError => (bool)GetValue(SystemNoticeIsErrorProperty);

    public static readonly DependencyProperty SystemNoticeOpacityProperty =
        DependencyProperty.Register(nameof(SystemNoticeOpacity), typeof(double), typeof(MainWindow), new PropertyMetadata(1d));
    public double SystemNoticeOpacity => (double)GetValue(SystemNoticeOpacityProperty);

    private string operationNotice = "";
    private bool operationNoticeIsError;
    private long? noticeStart;
    private long? jsonNoticeStart;

    private void SetNotice(string message, bool isError = false)
    {
        operationNotice = message;
        operationNoticeIsError = isError;
        noticeStart = message.Length > 0 && !isError ? Environment.TickCount64 : null;
    }

    private static double NoticeOpacity(long? start, long now)
    {
        if (start is null) return 1;
        const int holdMs = 3000, fadeMs = 400;
        long fadeElapsed = now - start.Value - holdMs;
        if (fadeElapsed <= 0) return 1;
        if (fadeElapsed >= fadeMs || !SystemParameters.ClientAreaAnimation) return 0;
        double t = (double)fadeElapsed / fadeMs;
        return 1 - t * t * (3 - 2 * t);
    }

    private void SetJsonStatus(string message, bool transient = false)
    {
        jsonNoticeStart = transient ? Environment.TickCount64 : null;
        JsonStatus.Opacity = 1;
        JsonStatus.Text = message;
    }

    private void RefreshFooterNotices(string hostError)
    {
        long now = Environment.TickCount64;
        bool hasHostError = hostError.Length > 0;
        double opacity = NoticeOpacity(noticeStart, now);
        if (opacity == 0) SetNotice("");
        if (hasHostError) opacity = 1;
        if (SystemNoticeOpacity != opacity) SetValue(SystemNoticeOpacityProperty, opacity);

        if (jsonNoticeStart.HasValue)
        {
            double jsonOpacity = NoticeOpacity(jsonNoticeStart, now);
            if (jsonOpacity == 0) UpdateJsonStatus();
            else JsonStatus.Opacity = jsonOpacity;
        }

        string message = hasHostError ? hostError : operationNotice;
        bool isError = hasHostError || operationNoticeIsError;
        if (SystemNotice != message) SetValue(SystemNoticeProperty, message);
        if (SystemNoticeIsError != isError) SetValue(SystemNoticeIsErrorProperty, isError);
    }
}
