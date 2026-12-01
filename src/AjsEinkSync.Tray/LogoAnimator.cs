using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AjsEinkSync.Tray;

/// <summary>
/// Logo AJS chuyển động, ghép từ 3 lớp SVG (Assets/logo-ring.svg, logo-disk.svg, logo-a.svg), cùng cách làm với
/// AJS Bundle Setup (AJS.SelfInstaller.Stub/Services/LogoAnimator.cs):
/// • Mở cửa sổ: vòng chữ quay vào chỗ, đĩa đỏ nở ra, chữ A bật lên;
/// • Sau đó lặp chu kỳ 5 giây: vòng chữ quay 1 vòng, đĩa + chữ A nhịp nhẹ, rồi nghỉ;
/// • Đang gửi lên màn: vòng chữ quay liên tục; xong thì quay về chu kỳ 5 giây.
/// </summary>
public sealed class LogoAnimator
{
    public static readonly TimeSpan CycleLength = TimeSpan.FromSeconds(5);
    private const double MotionSeconds = 1.6;

    private readonly UIElement _ring, _disk, _a;
    private readonly RotateTransform _ringRotate;
    private readonly ScaleTransform _diskScale, _aScale;
    private bool _busy;

    public LogoAnimator(UIElement ring, UIElement disk, UIElement a)
    {
        _ring = ring;
        _disk = disk;
        _a = a;
        _ringRotate = (RotateTransform)ring.RenderTransform;
        _diskScale = (ScaleTransform)disk.RenderTransform;
        _aScale = (ScaleTransform)a.RenderTransform;
    }

    private static DoubleAnimation Anim(double from, double to, double seconds, IEasingFunction? ease = null, double delay = 0) =>
        new(from, to, TimeSpan.FromSeconds(seconds))
        {
            EasingFunction = ease,
            BeginTime = TimeSpan.FromSeconds(delay),
            FillBehavior = FillBehavior.HoldEnd
        };

    private static KeyTime At(double seconds) => KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds));

    public void Intro()
    {
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        var back = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 };

        _ring.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 0.5));
        _ringRotate.BeginAnimation(RotateTransform.AngleProperty, Anim(-220, 0, 1.2, easeOut));

        _disk.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 0.35, null, 0.15));
        _diskScale.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(0.3, 1, 0.6, back, 0.15));
        _diskScale.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(0.3, 1, 0.6, back, 0.15));

        _a.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 0.3, null, 0.45));
        var pop = Anim(0, 1, 0.55, new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.8 }, 0.45);
        pop.Completed += (_, _) => { if (!_busy) StartCycle(); };
        _aScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        _aScale.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(0, 1, 0.55, new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.8 }, 0.45));
    }

    private void StartCycle()
    {
        var ring = new DoubleAnimationUsingKeyFrames { Duration = CycleLength, RepeatBehavior = RepeatBehavior.Forever };
        ring.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, At(0)));
        ring.KeyFrames.Add(new EasingDoubleKeyFrame(360, At(1.4), new CubicEase { EasingMode = EasingMode.EaseInOut }));
        ring.KeyFrames.Add(new DiscreteDoubleKeyFrame(360, At(CycleLength.TotalSeconds)));
        _ringRotate.BeginAnimation(RotateTransform.AngleProperty, ring);

        AnimationTimeline Beat(double peak)
        {
            var k = new DoubleAnimationUsingKeyFrames { Duration = CycleLength, RepeatBehavior = RepeatBehavior.Forever };
            k.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, At(0)));
            k.KeyFrames.Add(new LinearDoubleKeyFrame(1, At(1.1)));
            k.KeyFrames.Add(new EasingDoubleKeyFrame(peak, At(1.35), new SineEase { EasingMode = EasingMode.EaseOut }));
            k.KeyFrames.Add(new EasingDoubleKeyFrame(1, At(MotionSeconds), new SineEase { EasingMode = EasingMode.EaseInOut }));
            k.KeyFrames.Add(new LinearDoubleKeyFrame(1, At(CycleLength.TotalSeconds)));
            return k;
        }
        _diskScale.BeginAnimation(ScaleTransform.ScaleXProperty, Beat(1.04));
        _diskScale.BeginAnimation(ScaleTransform.ScaleYProperty, Beat(1.04));
        _aScale.BeginAnimation(ScaleTransform.ScaleXProperty, Beat(1.1));
        _aScale.BeginAnimation(ScaleTransform.ScaleYProperty, Beat(1.1));
    }

    /// <summary>Đang gửi lên màn: vòng chữ quay liên tục; xong thì quay về vị trí gốc rồi tiếp tục chu kỳ 5 giây.</summary>
    public void SetBusy(bool busy)
    {
        if (busy == _busy) return;
        _busy = busy;
        double from = _ringRotate.Angle % 360;
        if (busy)
        {
            _ringRotate.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(from, from + 360, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever });
        }
        else
        {
            var settle = Anim(from, 360, 0.8, new CubicEase { EasingMode = EasingMode.EaseOut });
            settle.Completed += (_, _) => { if (!_busy) StartCycle(); };
            _ringRotate.BeginAnimation(RotateTransform.AngleProperty, settle);
        }
    }
}
