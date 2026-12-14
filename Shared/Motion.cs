using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using System.Numerics;
using Windows.UI.ViewManagement;

namespace PersonalApps;

/// <summary>
/// The design system's motion. It moves only position, size and opacity, on the composition thread,
/// so it stays cheap. All of it is skipped when Windows' animation effects are off.
/// </summary>
public static class Motion
{
    private static readonly UISettings Ui = new();

    /// <summary>Windows' animation effects are on. Asked each time, as the setting can change while the app runs; read once, a change took effect only after a restart.</summary>
    public static bool Enabled => Ui.AnimationsEnabled;

    /// <summary>A pressed button shrinks to 96% and springs back.</summary>
    public static void AddPressScale(params Button[] buttons)
    {
        foreach (Button button in buttons)
        {
            Button b = button;
            b.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Scale(b, 0.96f, 120)), true);
            b.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Scale(b, 1f, 250)), true);
            b.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => Scale(b, 1f, 250)), true);
        }
    }

    /// <summary>
    /// Arrival: items fade in from 12px below at 96% size, one after another. Play it when a view first
    /// opens or new items appear, not on every refresh.
    /// </summary>
    public static void Arrive(IEnumerable<UIElement> items)
    {
        if (!Enabled) return;
        int index = 0;
        ScalarKeyFrameAnimation? fade = null;
        Vector3KeyFrameAnimation? rise = null, grow = null;
        foreach (UIElement item in items)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(item, true);
            Visual visual = ElementCompositionPreview.GetElementVisual(item);
            if (item is FrameworkElement element) visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, 0, 0);
            if (fade == null)
            {
                // Made once for all the items, each started with its own delay: an animation is a template, copied as
                // it starts. Each item had three of its own, and its own curve.
                Compositor compositor = visual.Compositor;
                // The design's small overshoot, as two steps: a little past the target, then settle.
                // A single curve that goes above 1 wasn't confirmed to work here.
                CubicBezierEasingFunction ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));
                fade = compositor.CreateScalarKeyFrameAnimation();
                fade.InsertKeyFrame(0f, 0f);
                fade.InsertKeyFrame(1f, 1f);
                rise = compositor.CreateVector3KeyFrameAnimation();
                rise.InsertKeyFrame(0f, new Vector3(0, 12, 0));
                rise.InsertKeyFrame(0.7f, new Vector3(0, -1, 0), ease);
                rise.InsertKeyFrame(1f, Vector3.Zero, ease);
                grow = compositor.CreateVector3KeyFrameAnimation();
                grow.InsertKeyFrame(0f, new Vector3(0.96f, 0.96f, 1f));
                grow.InsertKeyFrame(0.7f, new Vector3(1.01f, 1.01f, 1f), ease);
                grow.InsertKeyFrame(1f, Vector3.One, ease);
                foreach (KeyFrameAnimation animation in new KeyFrameAnimation[] { fade, rise, grow })
                {
                    animation.Duration = TimeSpan.FromMilliseconds(420);
                    animation.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
                }
            }
            fade.DelayTime = rise!.DelayTime = grow!.DelayTime = TimeSpan.FromMilliseconds(60 * Math.Min(index++, 8));
            visual.StartAnimation("Opacity", fade);
            visual.StartAnimation("Translation", rise);
            visual.StartAnimation("Scale", grow);
        }
    }

    /// <summary>Leaving: a quick fade out that speeds up, then <paramref name="done"/> runs. Arrive brings the item back.</summary>
    public static void Leave(UIElement item, Action done)
    {
        if (!Enabled)
        {
            done();
            return;
        }
        Visual visual = ElementCompositionPreview.GetElementVisual(item);
        Compositor compositor = visual.Compositor;
        CompositionScopedBatch batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, 0f, compositor.CreateCubicBezierEasingFunction(new Vector2(0.7f, 0f), new Vector2(1f, 0.5f)));
        fade.Duration = TimeSpan.FromMilliseconds(120);
        visual.StartAnimation("Opacity", fade);
        batch.Completed += (_, _) => done();
        batch.End();
    }

    private static void Scale(FrameworkElement element, float to, int milliseconds)
    {
        if (!Enabled) return;
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        Compositor compositor = visual.Compositor;
        visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 2, 0);
        Vector3KeyFrameAnimation animation = compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(1f, new Vector3(to, to, 1f), compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)));
        animation.Duration = TimeSpan.FromMilliseconds(milliseconds);
        visual.StartAnimation("Scale", animation);
    }
}
