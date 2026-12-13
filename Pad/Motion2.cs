using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.Foundation;

namespace Launchpad.Pad;

/// <summary>How a motion goes through its time: a cubic curve from (0, 0) to (1, 1), which Launchpad can work out as well as the compositor.</summary>
internal readonly record struct Curve(float X1, float Y1, float X2, float Y2)
{
    /// <summary>The design's own, for movement: 60% of the way after a tenth of its time.</summary>
    public static readonly Curve Standard = new(0.1f, 0.9f, 0.2f, 1f);
    /// <summary>The design's, for what leaves.</summary>
    public static readonly Curve Exit = new(0.7f, 0f, 1f, 0.5f);
    /// <summary>The same all the way, as macOS's Launchpad fades: a whole screen fading in on the standard curve reads as appearing at once.</summary>
    public static readonly Curve Even = new(0f, 0f, 1f, 1f);
    /// <summary>How macOS's Launchpad moves what it opens: it only slows down, as a parabola (measured frame by frame, 1 Dec 2026).</summary>
    public static readonly Curve Slowing = new(0.25f, 0.46f, 0.45f, 0.94f);
    /// <summary>The icons arriving, slowing a little towards the end, and leaving, the same backwards.</summary>
    public static readonly Curve Arriving = new(0.39f, 0.575f, 0.565f, 1f), Leaving = new(0.435f, 0f, 0.61f, 0.425f);
    /// <summary>A panel going back into its icon: it leaves at once and lands softly.</summary>
    public static readonly Curve Landing = new(0.3f, 0f, 0.2f, 1f);

    /// <summary>Each curve's easing, made once: any number of animations can share one (14 Dec 2026, a new one for every motion before).</summary>
    private static readonly Dictionary<Curve, CompositionEasingFunction> Made = new();
    private static Compositor? _madeBy;

    public CompositionEasingFunction Easing(Compositor c)
    {
        if (c != _madeBy)
        {
            Made.Clear();
            _madeBy = c;
        }
        if (!Made.TryGetValue(this, out CompositionEasingFunction? easing))
            Made[this] = easing = this == Even ? c.CreateLinearEasingFunction() : c.CreateCubicBezierEasingFunction(new Vector2(X1, Y1), new Vector2(X2, Y2));
        return easing;
    }

    /// <summary>How far along the motion is (0 to 1) at this share of its time (0 to 1).</summary>
    public float At(float time)
    {
        if (time <= 0) return 0;
        if (time >= 1) return 1;
        float low = 0, high = 1;
        for (int i = 0; i < 20; i++)
        {
            float middle = (low + high) / 2;
            if (Along(X1, X2, middle) < time) low = middle;
            else high = middle;
        }
        return Along(Y1, Y2, (low + high) / 2);
    }

    private static float Along(float first, float second, float s) => 3 * (1 - s) * (1 - s) * s * first + 3 * (1 - s) * s * s * second + s * s * s;
}

/// <summary>
/// Launchpad's own movements, in the design's curves. All of them are skipped when Windows'
/// animation effects are off. A motion that cuts another short goes on from where that one is on
/// screen: each one's start, time and curve are kept, and its place worked out from them. The
/// compositor can't be asked. It shows a motion's start and a cut equally late, so that is also the
/// place it has reached when the cut arrives.
///
/// Each animation names its starting value and sets the property to its end value as it starts: an
/// animation left to start "from where it is" starts from the last value set in code, not from where
/// the previous animation ended.
/// </summary>
internal static class Motion2
{
    /// <summary>Windows' animation effects are on (asked each time, see <see cref="PersonalApps.Motion.Enabled"/>).</summary>
    public static bool Enabled => PersonalApps.Motion.Enabled;

    /// <summary>How long a folder takes to open, as on macOS, and to close.</summary>
    public const int FolderMs = 280, FolderCloseMs = 220;

    /// <summary>The size the icons come in from and leave towards, as on macOS.</summary>
    private const float Away = 1.045f;

    /// <summary>The size a panel without an icon to grow out of comes in from.</summary>
    private const float PanelAway = 0.94f;

    private enum What { Opacity, Scale, Place }

    /// <summary>One property's motion.</summary>
    private sealed class Going(Vector3 from, Vector3 to, int ms, int delay, Curve curve)
    {
        private readonly long _start = Stopwatch.GetTimestamp();

        private float Time => (float)((Stopwatch.GetElapsedTime(_start).TotalMilliseconds - delay) / ms);

        public bool Over => Time >= 1;

        public Vector3 Now => Vector3.Lerp(from, to, curve.At(Time));
    }

    /// <summary>The motions of one element (or of one visual without an element), the latest of each property.</summary>
    private sealed class Motions
    {
        private readonly Going?[] _latest = new Going?[3];

        public Going? this[What what]
        {
            get => _latest[(int)what];
            set => _latest[(int)what] = value;
        }
    }

    private static readonly ConditionalWeakTable<object, Motions> Known = new();

    private static Visual VisualOf(object thing) => thing as Visual ?? ElementCompositionPreview.GetElementVisual((UIElement)thing);

    /// <summary>What a property is on screen: part way along its motion, or as it was last set.</summary>
    private static Vector3 Now(object thing, Visual visual, What what)
    {
        if (Known.TryGetValue(thing, out Motions? motions) && motions[what] is { Over: false } going) return going.Now;
        return what switch
        {
            What.Opacity => new Vector3(visual.Opacity),
            What.Scale => visual.Scale,
            _ => visual.Properties.TryGetVector3("Translation", out Vector3 place) == CompositionGetValueStatus.Succeeded ? place : Vector3.Zero,
        };
    }

    /// <summary>
    /// Moves a property and leaves it there; at once with no time, or with Windows' animation effects
    /// off. What was moving it stops. Returns null when there is nothing to move.
    /// </summary>
    private static Going? Play(object thing, Visual visual, What what, Vector3 from, Vector3 to, int ms, Curve curve, int delay = 0)
    {
        string name = what switch { What.Opacity => "Opacity", What.Scale => "Scale", _ => "Translation" };
        visual.StopAnimation(name);
        if (what == What.Opacity) visual.Opacity = to.X;
        else if (what == What.Scale) visual.Scale = to;
        else visual.Properties.InsertVector3(name, to);
        Motions motions = Known.GetOrCreateValue(thing);
        motions[what] = null;
        if (!Enabled || ms <= 0 || from == to) return null;
        Compositor c = visual.Compositor;
        KeyFrameAnimation a;
        if (what == What.Opacity)
        {
            ScalarKeyFrameAnimation scalar = c.CreateScalarKeyFrameAnimation();
            scalar.InsertKeyFrame(0f, from.X);
            scalar.InsertKeyFrame(1f, to.X, curve.Easing(c));
            a = scalar;
        }
        else
        {
            Vector3KeyFrameAnimation vector = c.CreateVector3KeyFrameAnimation();
            vector.InsertKeyFrame(0f, from);
            vector.InsertKeyFrame(1f, to, curve.Easing(c));
            a = vector;
        }
        a.Duration = TimeSpan.FromMilliseconds(ms);
        if (delay > 0)
        {
            a.DelayTime = TimeSpan.FromMilliseconds(delay);
            a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        }
        visual.StartAnimation(name, a);
        return motions[what] = new Going(from, to, ms, delay, curve);
    }

    /// <summary>Gathers the motions started from now on, for <see cref="Then"/>.</summary>
    private static CompositionScopedBatch Batch(Visual visual) => visual.Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);

    /// <summary>Runs <paramref name="done"/> once the motions started since <paramref name="batch"/> was made have finished, unless another motion has taken over from <paramref name="going"/> by then.</summary>
    private static void Then(CompositionScopedBatch batch, object thing, What what, Going? going, Action done)
    {
        batch.End();
        if (going == null) done();
        else
            batch.Completed += (_, _) =>
            {
                if (Known.TryGetValue(thing, out Motions? motions) && motions[what] == going) done();
            };
    }

    private static Visual Centred(FrameworkElement element, double width, double height)
    {
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = new Vector3((float)width / 2, (float)height / 2, 0);
        return visual;
    }

    private static Vector3 Size(double scale) => new((float)scale, (float)scale, 1);

    /// <summary>How opaque an element is on screen now, 0 to 1.</summary>
    public static double Shown(UIElement element) => Now(element, VisualOf(element), What.Opacity).X;

    public static void Scale(FrameworkElement element, float to, int ms)
    {
        Visual visual = Centred(element, element.ActualWidth, element.ActualHeight);
        Play(element, visual, What.Scale, Now(element, visual, What.Scale), Size(to), ms, Curve.Standard);
    }

    /// <summary>Moves an element sideways and leaves it there.</summary>
    public static void Shift(UIElement element, float to, int ms)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        Visual visual = VisualOf(element);
        Play(element, visual, What.Place, Now(element, visual, What.Place), new Vector3(to, 0, 0), ms, Curve.Slowing);
    }

    /// <summary>
    /// Slides an element from where it was, which is <paramref name="from"/> away from its new place. With
    /// <paramref name="further"/> that is where it was laid out, and what is left of a slide on its way is added.
    /// </summary>
    public static void SlideFrom(UIElement element, Vector2 from, bool further = false)
    {
        if (!Enabled) return;
        Visual visual = VisualOf(element);
        Vector3 start = new(from, 0);
        if (further) start += Now(element, visual, What.Place);
        Play(element, visual, What.Place, start, Vector3.Zero, 250, Curve.Standard);
    }

    /// <summary>
    /// An icon that came over from another page: it fades in where it goes (200 ms) rather than flying across the
    /// screen from one page to the other (Gu, 11 Dec 2026).
    /// </summary>
    public static void Appear(UIElement element)
    {
        if (!Enabled) return;
        Visual visual = VisualOf(element);
        Play(element, visual, What.Place, Vector3.Zero, Vector3.Zero, 0, Curve.Even);
        Play(element, visual, What.Opacity, Vector3.Zero, Vector3.One, 200, Curve.Standard);
    }

    /// <summary>
    /// Fades from what is on screen. <paramref name="done"/> runs once the fade has finished, unless another
    /// took over. <paramref name="even"/> fades evenly, <paramref name="slowing"/> as folders open.
    /// </summary>
    public static void Fade(UIElement element, float to, int ms, bool exit = false, Action? done = null, int delay = 0, bool even = false, bool slowing = false) =>
        Fade((object)element, to, ms, exit ? Curve.Exit : even ? Curve.Even : slowing ? Curve.Slowing : Curve.Standard, delay, done);

    public static void Fade(Visual visual, float to, int ms) => Fade(visual, to, ms, Curve.Standard, 0, null);

    private static void Fade(object thing, float to, int ms, Curve curve, int delay, Action? done)
    {
        Visual visual = VisualOf(thing);
        CompositionScopedBatch? batch = done != null ? Batch(visual) : null;
        Going? going = Play(thing, visual, What.Opacity, Now(thing, visual, What.Opacity), new Vector3(to), ms, curve, delay);
        if (batch != null) Then(batch, thing, What.Opacity, going, done!);
    }

    /// <summary>
    /// Opening: the icons come in from 104.5%, after <paramref name="delay"/>, while the whole window fades
    /// in (they have no fade of their own, as on macOS). With <paramref name="turned"/> they were leaving,
    /// and come back from where they are.
    /// </summary>
    public static void Arrive(FrameworkElement element, int ms, int delay, bool turned)
    {
        Visual visual = Centred(element, element.ActualWidth, element.ActualHeight);
        Play(element, visual, What.Scale, turned ? Now(element, visual, What.Scale) : Size(Away), Vector3.One, ms, Curve.Arriving, delay);
    }

    /// <summary>Closing: the icons leave towards 104.5% while the whole window fades out. <see cref="Arrive"/> or <see cref="Still"/> puts them back.</summary>
    public static void Depart(FrameworkElement element, int ms)
    {
        if (!Enabled) return;
        Visual visual = Centred(element, element.ActualWidth, element.ActualHeight);
        Play(element, visual, What.Scale, Now(element, visual, What.Scale), Size(Away), ms, Curve.Leaving);
    }

    /// <summary>Back to its own size at once.</summary>
    public static void Still(FrameworkElement element)
    {
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        Play(element, visual, What.Scale, Vector3.One, Vector3.One, 0, Curve.Even);
    }

    /// <summary>
    /// A panel growing out of a small square (a folder's icon) into its own place, as macOS's Launchpad
    /// opens a folder: 280 ms, only slowing down, seen from its first frames. <paramref name="icon"/> and
    /// <paramref name="place"/> are in the same coordinates, <paramref name="place"/> being where the panel
    /// is laid out. With <paramref name="turned"/> it was shrinking back and turns round where it is, in less
    /// time. Returns the time it takes.
    /// </summary>
    public static int GrowFrom(FrameworkElement element, Rect icon, Rect place, bool turned = false)
    {
        Visual visual = Panel(element, place);
        (Vector3 small, Vector3 offset) = Into(icon, place);
        Vector3 size = turned ? Now(element, visual, What.Scale) : small;
        Vector3 from = turned ? Now(element, visual, What.Place) : offset;
        Vector3 shown = turned ? Now(element, visual, What.Opacity) : Vector3.Zero;
        int ms = TimeLeft(FolderMs, size, Vector3.One, small);
        Play(element, visual, What.Opacity, shown, Vector3.One, 80, Curve.Even);
        Play(element, visual, What.Scale, size, Vector3.One, ms, Curve.Slowing);
        Play(element, visual, What.Place, from, Vector3.Zero, ms, Curve.Slowing);
        return ms;
    }

    /// <summary>The reverse of <see cref="GrowFrom"/>: the panel shrinks back into the icon and fades, in 220 ms, or less when it hadn't grown far. Returns the time it takes.</summary>
    public static int ShrinkInto(FrameworkElement element, Rect place, Rect icon, Action done)
    {
        Visual visual = Panel(element, place);
        (Vector3 small, Vector3 offset) = Into(icon, place);
        Vector3 size = Now(element, visual, What.Scale), from = Now(element, visual, What.Place), shown = Now(element, visual, What.Opacity);
        int ms = TimeLeft(FolderCloseMs, size, small, Vector3.One);
        // Seen until it is over a third of the way.
        int seen = ms * 35 / 100;
        CompositionScopedBatch batch = Batch(visual);
        Play(element, visual, What.Scale, size, small, ms, Curve.Landing);
        Play(element, visual, What.Place, from, offset, ms, Curve.Landing);
        Then(batch, element, What.Opacity, Play(element, visual, What.Opacity, shown, Vector3.Zero, ms - seen, Curve.Even, seen), done);
        return ms;
    }

    /// <summary>A panel with no icon to grow out of comes in from 94%, as fast as one that has. Returns the time it takes.</summary>
    public static int Rise(FrameworkElement element, Rect place, bool turned = false)
    {
        Visual visual = Panel(element, place);
        Vector3 size = turned ? Now(element, visual, What.Scale) : Size(PanelAway);
        Vector3 shown = turned ? Now(element, visual, What.Opacity) : Vector3.Zero;
        int ms = TimeLeft(FolderMs, size, Vector3.One, Size(PanelAway));
        Play(element, visual, What.Opacity, shown, Vector3.One, Math.Min(ms, 200), Curve.Slowing);
        Play(element, visual, What.Scale, size, Vector3.One, ms, Curve.Slowing);
        Play(element, visual, What.Place, Vector3.Zero, Vector3.Zero, 0, Curve.Even);
        return ms;
    }

    /// <summary>The reverse of <see cref="Rise"/>, in 150 ms.</summary>
    public static int Sink(FrameworkElement element, Rect place, Action done)
    {
        Visual visual = Panel(element, place);
        Vector3 size = Now(element, visual, What.Scale), shown = Now(element, visual, What.Opacity);
        CompositionScopedBatch batch = Batch(visual);
        Play(element, visual, What.Scale, size, Size(size.X * PanelAway), 150, Curve.Leaving);
        Then(batch, element, What.Opacity, Play(element, visual, What.Opacity, shown, Vector3.Zero, 150, Curve.Even), done);
        return 150;
    }

    private static Visual Panel(FrameworkElement element, Rect place)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        return Centred(element, place.Width, place.Height);
    }

    /// <summary>The size and offset that put a panel over an icon. One scale for both sides, so the content isn't squashed: the panel is as wide as the icon.</summary>
    private static (Vector3 Scale, Vector3 Offset) Into(Rect icon, Rect place) =>
        (Size(Math.Clamp(icon.Width / Math.Max(1, place.Width), 0.08, 1)),
            new Vector3((float)(icon.X + icon.Width / 2 - (place.X + place.Width / 2)), (float)(icon.Y + icon.Height / 2 - (place.Y + place.Height / 2)), 0));

    /// <summary>The time for what is left of the way to <paramref name="to"/>, the whole way being from <paramref name="start"/>: in step with the way, but no less than 40%, so a short one is still seen.</summary>
    private static int TimeLeft(int ms, Vector3 now, Vector3 to, Vector3 start) =>
        (int)(ms * Math.Clamp(Math.Abs(now.X - to.X) / Math.Max(0.001f, Math.Abs(start.X - to.X)), 0.4f, 1f));
}
