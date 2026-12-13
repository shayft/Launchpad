using Microsoft.UI.Composition;
using Microsoft.UI.Composition.Interactions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using System.Diagnostics;
using System.Numerics;
using PersonalApps;
using Windows.Foundation;

namespace Launchpad.Pad;

/// <summary>
/// Turning pages. The pages sit side by side on one strip, moved by the compositor's interaction
/// tracker (the engine WinUI's own scrollers are built on):
/// - a precision touchpad's sideways swipe goes straight to the tracker and follows the fingers;
/// - pressing the grid with the mouse (or a finger) stops the pages where they are, also mid-slide,
///   and dragging moves them from exactly there; a press while they move never takes a tile;
/// - when the fingers lift or the pointer lets go, the strip carries on at that speed and settles
///   on a page: the next one when the swipe, carried on by its speed, would go more than 15% of the
///   way, otherwise back, at most one page per swipe;
/// - one mouse-wheel notch is one page, with at most one more waiting while a page slides;
/// - the dot moves once the new page is half in view.
/// Every settle and slide is a curve the compositor plays on every frame, starting at the speed the
/// strip already has.
///
/// The pages show the tracker's position while it follows fingers or the pointer, but a settle or
/// slide plays on the pages themselves, with the tracker sent the same way unseen. Asking the
/// tracker to change course when the fingers lift (to its own page snap, or to an animation) held
/// it still for two or three frames first, a visible hitch in nearly every flick, measured with a
/// real touchpad on 18 Nov 2026; coasting freely it didn't. So the tracker coasts freely, the pages
/// keep showing it until the settle takes over from exactly where they are, and once the tracker
/// has arrived the pages show it again.
///
/// Even coasting freely, the tracker holds still for one frame as it starts to coast, a median 13 ms
/// after the fingers lift. Launchpad reads the lift from the touchpad's own reports about 1 ms after
/// it happens, so the settle starts then, before that frame, and the tracker is sent after the pages
/// once it lets go. Gu's flicks on 19 Nov 2026: a held frame in 24 of 28 flicks settled when the
/// tracker let go, 3 of 74 settled at the touchpad's report.
/// </summary>
internal sealed partial class PadWindow
{
    private InteractionTracker _tracker = null!;
    private VisualInteractionSource _touchpad = null!;
    private CompositionPropertySet _snap = null!;
    /// <summary>"X": where the pages are shown. While following, it is the tracker's position (plus a fading difference); during a slide, the slide plays on it.</summary>
    private CompositionPropertySet _view = null!;
    /// <summary>
    /// For following again mid-slide without a jump: during a slide "S" copies where the slide has
    /// the pages and "T" where the tracker is; at the switch both are frozen, and the pages show the
    /// tracker plus (S − T) × "E", with E fading from 1 to 0 over 150 ms. (The tracker runs a few
    /// frames behind the slide, so without this the pages jumped back by those frames.) Every switch
    /// takes two frames, first the copies, then the pages, so the expressions never refer to each
    /// other in a loop, even for a moment.
    /// </summary>
    private CompositionPropertySet _latch = null!;
    private ExpressionAnimation _follow = null!, _copySlide = null!, _copyTracker = null!;
    /// <summary>Motions that are the same every time, made once (see <see cref="SetUpPages"/>).</summary>
    private ScalarKeyFrameAnimation _hold = null!, _unlatch = null!, _press = null!;
    private Vector3KeyFrameAnimation _probe = null!;
    private bool _following = true;
    /// <summary>Counts slides, so a finished one that has since been replaced is ignored.</summary>
    private int _slideId;
    /// <summary>The last slide has finished on screen and the pages wait for the tracker to arrive.</summary>
    private bool _slideShown;
    private float _slideToX;
    /// <summary>The tracker is following fingers, coasting or animating: anything but resting.</summary>
    private bool _trackerBusy;
    /// <summary>
    /// A press holds the pages: from the frame of the press they show where they were then, even
    /// mid-slide, plus the drag, latch "D", kept between latch "Lo" and "Hi". The compositor knows
    /// that place exactly ("this.StartingValue"); Launchpad knows it at first from its own model of
    /// the slide, then exactly once the tracker has been sent there and reported it.
    /// </summary>
    private bool _held;
    private float _heldAt, _heldD, _heldLo, _heldHi;
    /// <summary>The drag's own limits: a page either way from where the press started. "Lo" and "Hi" leave room beyond them at the strip's ends, where the pages stretch.</summary>
    private float _hardLo, _hardHi;
    private bool _heldExact;
    /// <summary>The tracker's request that goes to where the pages were held, or -1.</summary>
    private int _probeRequest = -1;
    /// <summary>The slide now playing on the pages, so Launchpad can tell where they are on screen: from and to (pages), when it started, its length (s), starting slope and how far along it started.</summary>
    private double _slideFrom, _slideTarget, _slideSeconds, _slideSlope, _slideSkip;
    private long _slideStartMs;
    private Compositor _compositor = null!;
    /// <summary>The strip's position in screen units, as the tracker last reported it.</summary>
    private float _trackerX;
    /// <summary>When the tracker last reported a position, and the strip's speed then, in pages per second.</summary>
    private long _movedAt;
    private double _speed;
    /// <summary>For the speed: when (Stopwatch ticks) and where the last position that counted was heard, and whether the speed is of a step since the pages last rested.</summary>
    private long _speedTicks;
    private float _speedX;
    private bool _speedStepped;
    /// <summary>
    /// The fingers' places in the touchpad's last four reports while two or more touched: time in
    /// seconds (by the touchpad's own clock where it has one) and the middle of the fingers as a share
    /// of the pad's width. After the lift they stay for <see cref="FingerSpeed"/>; the next contact starts again.
    /// </summary>
    private readonly List<(double T, double X)> _trail = new(4);
    private int _trailFingers, _trailScan = -1;
    /// <summary>When two or more fingers last landed.</summary>
    private long _landedAt;
    /// <summary>Pages per pad width, learned each time Windows' engine reports its own speed after a lift (0 until the first). Its sign is the scrolling direction set in Windows.</summary>
    private double _padGain;
    /// <summary>The fingers' speed at the last lift (pad widths a second), until Windows' engine has reported its own; NaN when it couldn't be read.</summary>
    private double _liftFingers = double.NaN;
    private bool _wheelQueued;
    private int _shownDot = -1;
    /// <summary>The page a slide started by Launchpad is heading to, or -1.</summary>
    private int _slidingTo = -1;
    /// <summary>The tracker is moving the strip by itself: a slide or a swipe.</summary>
    private bool _viewMoving;
    /// <summary>The page a touchpad swipe started on.</summary>
    private int _touchStart;
    /// <summary>Where the strip was last put while following the pointer, in pages.</summary>
    private double _followPos;
    private double _boundsWidth;
    private int _boundsPages = -1;
    private Glide? _glide;
    private DispatcherQueueTimer? _glideQuiet;
    private Swipe? _swipe;
    /// <summary>The tracker follows fingers on the touchpad (its Interacting state).</summary>
    private bool _trackerInteracting;
    /// <summary>The settle started when the touchpad reported the fingers lifting, before the tracker let go; once it does, it is sent after the pages.</summary>
    private bool _trackerToPages;
    /// <summary>The tracker follows the pages, unseen, until the settle has finished.</summary>
    private bool _trackerAlong;
    private long _liftedAt;
    /// <summary>Fingers touching the touchpad in its last report.</summary>
    private int _fingers;

    /// <summary>
    /// Wheel steps smaller than a notch: a touchpad that isn't a precision one, or a smooth wheel.
    /// The gesture ends after 90 ms without a step.
    /// </summary>
    private sealed class Glide
    {
        public double StartPos;
        public int StartPage;
        public double SumX, SumY;
        /// <summary>0 until the fingers clearly go one way; then 1 sideways (the page follows) or 2 up and down (one page per swipe).</summary>
        public int Axis;
        public bool Turned;
    }

    /// <summary>Empty space held with the mouse or a finger: a click closes, a drag turns the page.</summary>
    private sealed class Swipe
    {
        public double StartX;
        public int StartPage;
        public bool Moving;
        /// <summary>The press stopped pages that were moving: letting go without dragging lets them settle instead of closing.</summary>
        public bool Caught;
        /// <summary>How far the pointer has dragged the pages, in pixels, before keeping them in bounds.</summary>
        public double Offset;
        public readonly List<(long Ms, double X)> Samples = new();
    }

    /// <summary>Hears the tracker. Its calls arrive on the window's thread. An error in one would end the app (see Safe).</summary>
    private sealed partial class TrackerOwner(PadWindow pad) : IInteractionTrackerOwner
    {
        public void CustomAnimationStateEntered(InteractionTracker sender, InteractionTrackerCustomAnimationStateEnteredArgs args)
        {
            pad._viewMoving = true;
            pad._trackerBusy = true;
        }

        public void IdleStateEntered(InteractionTracker sender, InteractionTrackerIdleStateEnteredArgs args)
        {
            try { pad.TrackerIdle(args.RequestId); }
            catch (Exception e) { Safe.Report(e, "pages at rest"); }
        }

        public void InertiaStateEntered(InteractionTracker sender, InteractionTrackerInertiaStateEnteredArgs args)
        {
            try { pad.TrackerLetGo(args.PositionVelocityInPixelsPerSecond.X); }
            catch (Exception e) { Safe.Report(e, "pages let go"); }
        }

        public void InteractingStateEntered(InteractionTracker sender, InteractionTrackerInteractingStateEnteredArgs args)
        {
            try { pad.TrackerInteracting(); }
            catch (Exception e) { Safe.Report(e, "pages taken"); }
        }

        public void RequestIgnored(InteractionTracker sender, InteractionTrackerRequestIgnoredArgs args) { }

        public void ValuesChanged(InteractionTracker sender, InteractionTrackerValuesChangedArgs args)
        {
            try { pad.TrackerMoved(args.Position.X); }
            catch (Exception e) { Safe.Report(e, "pages moved"); }
        }
    }

    /// <summary>How far a swipe, carried on by its speed, has to go for the page to turn: 15% of a page.</summary>
    private const double TurnAt = 0.15;

    /// <summary>How far a swipe's speed carries it when judging whether the page turns: the distance it would go in this many seconds.</summary>
    private const double Carry = 0.15;

    private int LastPage => Math.Max(0, _pages.Count - 1);

    private static long NowMs => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;

    /// <summary>Where the strip is, in pages: 0 shows the first page, 1.5 is half way between the second and the third.</summary>
    private double CurrentPos() => _m.W > 0 ? _trackerX / _m.W : 0;

    /// <summary>The strip's speed now, in pages per second (0 when it hasn't moved for a few frames).</summary>
    private double CurrentSpeed() => NowMs - _movedAt > 40 ? 0 : _speed;

    /// <summary>Where the pages are on screen, in pages: held by a press, part way along a slide, or showing the tracker.</summary>
    private double ShownPos()
    {
        if (_m.W <= 0) return 0;
        if (_held) return Math.Clamp(_heldAt + _heldD, _heldLo, _heldHi) / _m.W;
        if (_following) return CurrentPos();
        if (_slideShown) return _slideTarget;
        // The compositor shows a slide's first frame about one frame after it is started.
        double t = Math.Clamp((NowMs - _slideStartMs - 8) / (_slideSeconds * 1000) + _slideSkip, 0, 1);
        return _slideFrom + (_slideTarget - _slideFrom) * Hermite(t, _slideSlope);
    }

    /// <summary>How far along a slide's curve is at time <paramref name="t"/> (0 to 1) when it starts at <paramref name="slope"/> times its average speed.</summary>
    private static double Hermite(double t, double slope) => slope * t * (1 - t) * (1 - t) + 3 * t * t * (1 - t) + t * t * t;

    /// <summary>The pages are moving on screen: a slide or a settle playing, or fingers on the touchpad.</summary>
    private bool PagesMoving =>
        (_following && _trackerBusy) ||
        (!_following && !_held && !_slideShown && NowMs < _slideStartMs + 8 + _slideSeconds * 1000 * (1 - _slideSkip));

    private void SetUpPages()
    {
        Visual host = ElementCompositionPreview.GetElementVisual(_pagesHost);
        _compositor = host.Compositor;
        _tracker = InteractionTracker.CreateWithOwner(_compositor, new TrackerOwner(this));
        _tracker.MinPosition = Vector3.Zero;
        _tracker.MaxPosition = Vector3.Zero;
        // Precision touchpad swipes over the pages go to the tracker without passing through the app.
        _touchpad = VisualInteractionSource.Create(host);
        _touchpad.ManipulationRedirectionMode = VisualInteractionSourceRedirectionMode.CapableTouchpadOnly;
        _touchpad.PositionXSourceMode = InteractionSourceMode.EnabledWithInertia;
        _touchpad.PositionYSourceMode = InteractionSourceMode.Disabled;
        _touchpad.ScaleSourceMode = InteractionSourceMode.Disabled;
        _tracker.InteractionSources.Add(_touchpad);
        // No page snap of the tracker's own: when the fingers lift it coasts freely, slowing gently,
        // for the frame or two until the settle takes over on the pages.
        _tracker.PositionInertiaDecayRate = new Vector3(0.8f);
        _snap = _compositor.CreatePropertySet();
        _snap.InsertScalar("W", 1);
        _view = _compositor.CreatePropertySet();
        _view.InsertScalar("X", 0);
        _latch = _compositor.CreatePropertySet();
        _latch.InsertScalar("S", 0);
        _latch.InsertScalar("T", 0);
        _latch.InsertScalar("E", 0);
        _latch.InsertScalar("D", 0);
        _latch.InsertScalar("Lo", 0);
        _latch.InsertScalar("Hi", 0);
        _follow =_compositor.CreateExpressionAnimation("tracker.Position.X + (latch.S - latch.T) * latch.E");
        _follow.SetReferenceParameter("tracker", _tracker);
        _follow.SetReferenceParameter("latch", _latch);
        _copySlide = _compositor.CreateExpressionAnimation("view.X");
        _copySlide.SetReferenceParameter("view", _view);
        _copyTracker = _compositor.CreateExpressionAnimation("tracker.Position.X");
        _copyTracker.SetReferenceParameter("tracker", _tracker);
        _view.StartAnimation("X", _follow);
        // Holds a property at the value it has when it starts. (A keyframe that is an expression is worked out again on
        // every frame; "this.StartingValue" is fixed at the start.)
        _hold = _compositor.CreateScalarKeyFrameAnimation();
        _hold.InsertExpressionKeyFrame(0f, "this.StartingValue");
        _hold.InsertExpressionKeyFrame(1f, "this.StartingValue");
        _hold.Duration = TimeSpan.FromMilliseconds(100);
        // The difference between the frozen copies fading out (see Follow).
        _unlatch = _compositor.CreateScalarKeyFrameAnimation();
        _unlatch.InsertKeyFrame(0f, 1f);
        _unlatch.InsertKeyFrame(1f, 0f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.25f, 0.1f), new Vector2(0.25f, 1f)));
        _unlatch.Duration = TimeSpan.FromMilliseconds(150);
        // A press holding the pages (see HoldPages): "this.StartingValue" is where they are in the frame the hold starts,
        // and the keyframes, being expressions, show the drag as it changes.
        const string place = "Clamp(this.StartingValue + latch.D, latch.Lo, latch.Hi)";
        _press = _compositor.CreateScalarKeyFrameAnimation();
        _press.InsertExpressionKeyFrame(0f, place, _compositor.CreateLinearEasingFunction());
        _press.InsertExpressionKeyFrame(1f, place, _compositor.CreateLinearEasingFunction());
        _press.SetReferenceParameter("latch", _latch);
        _press.Duration = TimeSpan.FromHours(1);
        // The tracker sent to where a press holds the pages, to report it.
        _probe = _compositor.CreateVector3KeyFrameAnimation();
        _probe.InsertExpressionKeyFrame(0f, "Vector3(view.X - latch.D, 0, 0)");
        _probe.InsertExpressionKeyFrame(1f, "Vector3(view.X - latch.D, 0, 0)");
        _probe.SetReferenceParameter("view", _view);
        _probe.SetReferenceParameter("latch", _latch);
        _probe.Duration = TimeSpan.FromMilliseconds(34);
        _root.PointerWheelChanged += OnWheel;
    }

    /// <summary>
    /// A page follows the tracker (or a slide) on the compositor, every frame, from its own place in
    /// the row. Each page moves by itself: one strip four screens wide made WinUI fill in a picture
    /// of it the first time each part came into view, which stalled the first slide to page 3 or 4
    /// after every open.
    /// </summary>
    private void FollowTracker(Canvas page, int index)
    {
        // The copies are mentioned at zero weight, so the compositor surely keeps them up to date
        // (they must be right at the moment they are frozen) even if it skips values nothing shows.
        ExpressionAnimation follow = _compositor.CreateExpressionAnimation("Vector3(index * snap.W - view.X + 0 * (latch.S - latch.T), 0, 0)");
        follow.SetReferenceParameter("snap", _snap);
        follow.SetReferenceParameter("view", _view);
        follow.SetReferenceParameter("latch", _latch);
        follow.SetScalarParameter("index", index);
        follow.Target = "Translation";
        page.StartAnimation(follow);
    }

    /// <summary>
    /// The pages show the tracker again. Mid-slide (<paramref name="blend"/>), they start from where
    /// the slide had them, and the difference to the tracker fades out over 150 ms.
    /// </summary>
    private void Follow(bool blend)
    {
        if (_following) return;
        // The tracker follows the pages: it is put where they are, so the two never follow each other.
        if (_trackerAlong && _m.W > 0)
        {
            _trackerAlong = false;
            _tracker.TryUpdatePosition(new Vector3((float)(ShownPos() * _m.W), 0, 0));
        }
        _following = true;
        _held = false;
        int id = ++_slideId;
        _slideShown = false;
        // First frame: freeze the copies of the slide and of the tracker (or let them go).
        if (blend)
        {
            _latch.StartAnimation("S", _hold);
            _latch.StartAnimation("T", _hold);
        }
        else
        {
            _latch.StopAnimation("S");
            _latch.StopAnimation("T");
        }
        // Next frame: the pages show the tracker, plus the frozen difference fading out.
        AfterFrames(1, () =>
        {
            if (id != _slideId) return;
            if (blend) _latch.StartAnimation("E", _unlatch);
            else
            {
                _latch.StopAnimation("E");
                _latch.InsertScalar("E", 0);
            }
            _view.StartAnimation("X", _follow);
        });
    }

    /// <summary>Once a slide has finished on screen and the tracker has arrived too, the pages show the tracker again.</summary>
    private void TryFollow()
    {
        if (_following || !_slideShown || _trackerBusy) return;
        Follow(blend: Math.Abs(_trackerX - _slideToX) > 0.5f);
    }

    private void TrackerMoved(float x)
    {
        InputSeen();
        long now = NowMs;
        HearSpeed(x);
        _movedAt = now;
        _trackerX = x;
        // Still following fingers well after the touchpad said they lifted: they didn't, so the pages show the tracker again.
        if (_trackerToPages && _trackerInteracting && now - _liftedAt > 80) Unsettle();
        // While a press holds the pages, the drag moves the dot instead.
        if (_m.W > 0 && !_held) ShowDot((int)Math.Round(x / _m.W));
    }

    /// <summary>
    /// The strip's speed from the positions the tracker reports, each step averaged with the ones
    /// before. Time is counted finely, positions heard together count as one step, and the first step
    /// is the speed. It used to count whole milliseconds and start every run from 0: two positions heard
    /// in the same millisecond (the window thread had been busy) set the speed back to 0, and after the
    /// first two positions of a swipe it read half the real speed (a review's finding, 27 Nov 2026).
    /// </summary>
    private void HearSpeed(float x)
    {
        long ticks = Stopwatch.GetTimestamp();
        double seconds = (ticks - _speedTicks) / (double)Stopwatch.Frequency;
        if (_m.W <= 0 || _speedTicks == 0 || seconds >= 0.05)
        {
            // Resting until now: this position is where the next step starts.
            _speed = 0;
            _speedStepped = false;
        }
        else if (seconds < 0.002) return;
        else
        {
            double speed = (x - _speedX) / _m.W / seconds;
            _speed = _speedStepped ? _speed * 0.5 + speed * 0.5 : speed;
            _speedStepped = true;
        }
        _speedTicks = ticks;
        _speedX = x;
    }

    /// <summary>Keeps the fingers' last few places while two or more touch (see <see cref="_trail"/>).</summary>
    private void TrailFingers(int touching, double middleX, int scan)
    {
        if (touching < 2 || double.IsNaN(middleX))
        {
            _trailFingers = 0;
            return;
        }
        double t = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        if (touching != _trailFingers)
        {
            // Another finger came or went: the middle jumps, so the trail starts again.
            _trail.Clear();
            _trailFingers = touching;
        }
        else if (scan >= 0 && _trailScan >= 0 && _trail.Count > 0) t = _trail[^1].T + ((scan - _trailScan) & 0xFFFF) / 10000.0;
        _trailScan = scan;
        if (_trail.Count == 4) _trail.RemoveAt(0);
        _trail.Add((t, middleX));
    }

    /// <summary>The fingers' sideways speed over the touchpad's last four reports (about 23 ms), in pad widths a second, or NaN with fewer than three.</summary>
    private double FingerSpeed()
    {
        if (_trail.Count < 3) return double.NaN;
        double seconds = _trail[^1].T - _trail[0].T;
        return seconds is > 0.004 and < 0.06 ? (_trail[^1].X - _trail[0].X) / seconds : double.NaN;
    }

    /// <summary>A contact shorter than this is a flick, whose speed is read mostly from the fingers.</summary>
    private const int FlickMs = 250;

    /// <summary>
    /// The pages' speed as the fingers lift, in pages a second. A swipe's own positions give it well,
    /// but they reach the window thread two or three frames late, and a quick flick leaves only a few of
    /// them, now and then read as far too slow: the pages then went back to the page they came from. So
    /// a flick takes 80% of the fingers' own speed (once it is known how many pages a pad width is
    /// worth) and 20% of the positions'. Against the speed Windows' engine reports a moment later, in
    /// 171 of Gu's swipes (recorded 27 Nov 2026): under three quarters of it 2 times (8
    /// before, 1 from the fingers alone), over 1.4 times it 3 (10, and 12 from the fingers alone, which
    /// read slow swipes too fast), another page chosen 0 (4, 0). 60 to 100% and 150 to 400 ms did about
    /// as well; with the positions heard late on purpose, more of the fingers did better.
    /// </summary>
    private double LiftSpeed()
    {
        double pages = CurrentSpeed(), fingers = FingerSpeed();
        _liftFingers = fingers;
        if (_padGain == 0 || double.IsNaN(fingers) || NowMs - _landedAt >= FlickMs) return pages;
        return 0.8 * fingers * _padGain + 0.2 * pages;
    }

    /// <summary>Windows' engine reported its own speed after a lift (pages a second): how many pages a pad width is worth follows it, a little each time.</summary>
    private void LearnPadGain(double engine)
    {
        double fingers = _liftFingers;
        _liftFingers = double.NaN;
        if (double.IsNaN(fingers) || Math.Abs(fingers) < 0.5 || Math.Abs(engine) < 0.5) return;
        double gain = engine / fingers;
        if (Math.Abs(gain) is < 0.2 or > 5) return;
        _padGain = _padGain == 0 || Math.Sign(gain) != Math.Sign(_padGain) ? gain : _padGain * 0.7 + gain * 0.3;
    }

    private void TrackerInteracting()
    {
        _viewMoving = true;
        _trackerBusy = true;
        _trackerInteracting = true;
        _trackerToPages = false;
        // The fingers took the tracker off its course after the pages.
        _trackerAlong = false;
        _glide = null;
        // Fingers on the touchpad: the pages follow them, also when they land mid-slide.
        Follow(blend: true);
        _touchStart = (int)Math.Round(CurrentPos());
    }

    /// <summary>
    /// The touchpad reported how many fingers touch it. Fewer than two left while they drive the
    /// tracker: the fingers lifted, and the settle starts now, a median 13 ms before the tracker
    /// would let go by itself. The tracker holds still for a frame when it starts to coast, and the
    /// pages showed that hold in nearly every flick; now they are on their own curve by then, and the
    /// tracker is sent after them once it lets go (see <see cref="TouchpadContacts"/>).
    /// </summary>
    private void TouchpadFingers(int touching, double middleX, int scan)
    {
        TrailFingers(touching, middleX, scan);
        bool down = touching >= 2, was = _fingers >= 2;
        _fingers = touching;
        if (down == was) return;
        if (down)
        {
            _landedAt = NowMs;
            // Back on while the pages already settle and the tracker still follows them: they didn't lift after all.
            if (_trackerToPages && _trackerInteracting) Unsettle();
            return;
        }
        if (!_trackerInteracting || _trackerToPages || !_following || _held || _swipe != null || _m.W <= 0 || !Motion2.Enabled) return;
        // (The tracker's own speed reads 0 here.)
        double speed = LiftSpeed();
        _trackerToPages = true;
        _liftedAt = NowMs;
        Settle(_touchStart, CurrentPos(), speed, trackerLater: true);
        // Already on the page: nothing to settle, so the tracker finishes as usual.
        if (_following) _trackerToPages = false;
    }

    /// <summary>The fingers are still on the touchpad after all: the pages show the tracker again, from where the settle had them.</summary>
    private void Unsettle()
    {
        _trackerToPages = false;
        Follow(blend: true);
    }

    /// <summary>
    /// After a settle started from the touchpad's report, the tracker follows the pages, unseen, until
    /// they have arrived; then it is exactly on the page, and fingers landing on the way take the pages
    /// from where they are.
    /// </summary>
    private void SendTrackerAlong()
    {
        _trackerToPages = false;
        _trackerBusy = true;
        _viewMoving = true;
        double left = _slideSeconds * (1 - _slideSkip) - (NowMs - _slideStartMs - 8) / 1000.0;
        Vector3KeyFrameAnimation along = _compositor.CreateVector3KeyFrameAnimation();
        along.InsertExpressionKeyFrame(0f, "Vector3(view.X, 0, 0)");
        along.InsertExpressionKeyFrame(1f, "Vector3(view.X, 0, 0)");
        along.SetReferenceParameter("view", _view);
        along.Duration = TimeSpan.FromSeconds(Math.Max(0.05, left + 0.05));
        _trackerAlong = true;
        _tracker.TryUpdatePositionWithAnimation(along);
    }

    /// <summary>The fingers lifted from the touchpad: settle from the speed they had (pixels per second).</summary>
    private void TrackerLetGo(float pixelsPerSecond)
    {
        _viewMoving = true;
        _trackerBusy = true;
        _trackerInteracting = false;
        // The settle already started from the touchpad's report.
        if (_trackerToPages)
        {
            if (_m.W > 0) LearnPadGain(pixelsPerSecond / _m.W);
            SendTrackerAlong();
            return;
        }
        if (_swipe != null || _m.W <= 0) return;
        Settle(_touchStart, CurrentPos(), pixelsPerSecond / _m.W);
    }

    private void TrackerIdle(int request)
    {
        bool fromFingers = _trackerInteracting;
        _trackerInteracting = false;
        // Straight from the fingers to rest, with the settle already started from the touchpad's report.
        if (_trackerToPages)
        {
            SendTrackerAlong();
            return;
        }
        _trackerAlong = false;
        _viewMoving = false;
        _trackerBusy = false;
        _slidingTo = -1;
        _wheelQueued = false;
        _speed = 0;
        _speedStepped = false;
        // Where a slide, or a swipe the tracker handled, came to rest.
        if (_swipe == null && _glide == null && !_held && _m.W > 0) _page = Math.Clamp((int)Math.Round(CurrentPos()), 0, LastPage);
        if (_held && request == _probeRequest) HeldPlaceKnown(_tracker.Position.X);
        TryFollow();
        // Straight from the fingers to rest without coasting, and no settle yet: settle from here.
        if (fromFingers && _swipe == null && _glide == null && !_held && _following && _m.W > 0) Settle(_touchStart, CurrentPos(), 0);
    }

    /// <summary>The strip's ends and the page width, after the pages or the window's width changed.</summary>
    private void UpdateTrackerBounds()
    {
        if (_m.W <= 0 || (_boundsWidth == _m.W && _boundsPages == _pages.Count)) return;
        _boundsWidth = _m.W;
        _boundsPages = _pages.Count;
        _tracker.MaxPosition = new Vector3((float)(LastPage * _m.W), 0, 0);
        _snap.InsertScalar("W", (float)_m.W);
    }

    /// <summary>Puts the strip at a position on the next frame (following the pointer).</summary>
    private void SetPos(double pos)
    {
        _followPos = pos;
        if (_m.W <= 0) return;
        Follow(blend: false);
        _tracker.TryUpdatePosition(new Vector3((float)(pos * _m.W), 0, 0));
        ShowDot((int)Math.Round(pos));
    }

    /// <summary>A wheel notch, a dot or a key: slides to a page, carrying on from the speed the strip has now. Not while a press holds the pages.</summary>
    private void SlideTo(int page)
    {
        Steps.Note("turn the page");
        if (_held) return;
        // Past the first or the last page, resting there: a small bump says there is no more.
        if ((page < 0 || page > LastPage) && _slidingTo < 0 && !_trackerBusy && Math.Abs(ShownPos() - _page) < 0.01)
        {
            Bump(page < 0 ? -1 : 1);
            return;
        }
        MoveTo(page, CurrentSpeed(), leastStart: 1);
    }

    /// <summary>The pages nudge 3% of a page towards <paramref name="direction"/> and settle back, in 360 ms.</summary>
    private void Bump(int direction)
    {
        if (_m.W <= 0 || !Motion2.Enabled) return;
        float at = (float)(_page * _m.W);
        ScalarKeyFrameAnimation bump = _compositor.CreateScalarKeyFrameAnimation();
        bump.InsertExpressionKeyFrame(0f, "this.StartingValue");
        bump.InsertKeyFrame(0.3f, at + direction * (float)(_m.W * 0.03), _compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.6f), new Vector2(0.35f, 1f)));
        bump.InsertKeyFrame(1f, at, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f)));
        bump.Duration = TimeSpan.FromMilliseconds(360);
        int id = ++_slideId;
        _following = false;
        _slideShown = false;
        _slideToX = at;
        // As far as the rest of Launchpad is concerned, it is a slide that stays on the page.
        _slideFrom = _slideTarget = _page;
        _slideSeconds = 0.36;
        _slideSlope = 0;
        _slideSkip = 0;
        _slideStartMs = NowMs;
        CompositionScopedBatch batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        _view.StartAnimation("X", bump);
        batch.End();
        batch.Completed += (_, _) =>
        {
            if (id != _slideId) return;
            _slideShown = true;
            TryFollow();
        };
        StartCopies(id);
    }

    /// <summary>
    /// Moves to a page on a curve that starts at <paramref name="speed"/> (pages per second, towards
    /// the next page) and eases to a stop: a cubic Hermite curve, played by the compositor on every
    /// frame. It takes 0.22 s for a short way and up to 0.4 s for a whole page, less when the speed is
    /// high, so it never starts faster than it was going. <paramref name="leastStart"/> keeps a wheel
    /// notch from starting from standstill: its curve starts at least at the average speed.
    /// <paramref name="fromMotion"/>: the pages are moving (fingers just lifted, the pointer let go,
    /// a slide still going), so the curve starts one frame along. Swapping one motion for another
    /// held the pages still for a frame first (measured 19 Nov 2026); starting a frame along
    /// continues the motion instead.
    /// </summary>
    /// <param name="ahead">How long the pages have already been on their way, in seconds, beyond the one frame of <paramref name="fromMotion"/>: the time since the pointer last moved them.</param>
    /// <param name="trackerLater">The tracker still follows the fingers and would ignore being sent now: it goes after the pages once it lets go.</param>
    private void MoveTo(int page, double speed, double leastStart, bool fromMotion = false, double ahead = 0, bool trackerLater = false)
    {
        fromMotion |= Math.Abs(speed) > 0.05;
        page = Math.Clamp(page, 0, LastPage);
        if (page != _page)
        {
            // Nothing stays chosen, or being renamed, on a page that goes out of view: Enter opened an
            // icon that couldn't be seen (a review's finding, 26 Nov 2026).
            if (_openFolder == null) SelectTile(null);
            if (_renameBox != null) EndRename(save: true);
        }
        _page = page;
        if (_m.W <= 0) return;
        double from = ShownPos();
        // Held by a press whose place is known exactly: the curve starts there, not at whatever
        // the compositor last showed (the pointer's last move may not have reached it yet).
        float? startAt = _held && _heldExact ? Math.Clamp(_heldAt + _heldD, _heldLo, _heldHi) : null;
        double distance = page - from;
        Vector3 target = new((float)(page * _m.W), 0, 0);
        if (_following && Math.Abs(distance * _m.W) < 0.5)
        {
            _slidingTo = -1;
            _wheelQueued = false;
            if (distance != 0) _tracker.TryUpdatePosition(target);
            return;
        }
        if (!Motion2.Enabled)
        {
            Follow(blend: false);
            _tracker.TryUpdatePosition(target);
            return;
        }
        _held = false;
        double seconds = Math.Clamp(0.22 + 0.18 * Math.Abs(distance), 0.22, 0.4);
        // The curve's starting slope, as a multiple of its average speed.
        double start = Math.Abs(distance) > 1e-6 ? speed * seconds / distance : 0;
        if (start > 2.5)
        {
            seconds = Math.Max(0.15, 2.5 * distance / speed);
            start = speed * seconds / distance;
        }
        start = Math.Clamp(Math.Max(start, leastStart), -1, 2.5);
        _slidingTo = page;
        // With its handles a third of the way along in time, a cubic Bézier is a Hermite curve: it
        // starts at the given slope and ends at rest.
        CubicBezierEasingFunction curve = _compositor.CreateCubicBezierEasingFunction(new Vector2(1 / 3f, (float)(start / 3)), new Vector2(2 / 3f, 1f));
        TimeSpan duration = TimeSpan.FromSeconds(seconds);
        // On the pages: from exactly where they are this frame, whether they were showing the
        // tracker (coasting after a flick), held by the pointer or part way along an earlier slide.
        ScalarKeyFrameAnimation shown = _compositor.CreateScalarKeyFrameAnimation();
        if (startAt is { } at) shown.InsertKeyFrame(0f, at);
        else shown.InsertExpressionKeyFrame(0f, "this.StartingValue");
        shown.InsertKeyFrame(1f, target.X, curve);
        shown.Duration = duration;
        int id = ++_slideId;
        _following = false;
        _slideShown = false;
        _slideToX = target.X;
        double skip = fromMotion ? Math.Min(0.1, (0.0085 + Math.Clamp(ahead, 0, 0.03)) / seconds) : 0;
        _slideFrom = startAt is { } known ? known / _m.W : from;
        _slideTarget = page;
        _slideSeconds = seconds;
        _slideSlope = start;
        _slideSkip = skip;
        _slideStartMs = NowMs;
        CompositionScopedBatch batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        _view.StartAnimation("X", shown);
        if (skip > 0 && _view.TryGetAnimationController("X") is { } playing) playing.Progress = (float)skip;
        batch.End();
        batch.Completed += (_, _) =>
        {
            if (id != _slideId) return;
            _slideShown = true;
            TryFollow();
        };
        StartCopies(id);
        if (trackerLater) return;
        // The tracker, unseen, the same way, so it is on the page when the pages show it again.
        // (It starts a few frames later; nobody sees it until it has arrived.)
        Vector3KeyFrameAnimation same = _compositor.CreateVector3KeyFrameAnimation();
        same.InsertExpressionKeyFrame(0f, "this.StartingValue");
        same.InsertKeyFrame(1f, target, curve);
        same.Duration = duration;
        _trackerAlong = false;
        _tracker.TryUpdatePositionWithAnimation(same);
    }
    public void GoToPage(int page) => SlideTo(page);

    /// <summary>Puts a page in view at once, without a slide: the grid is out of sight just then, behind the search results.</summary>
    private void JumpToPage(int page)
    {
        page = Math.Clamp(page, 0, LastPage);
        if (page == _page) return;
        _page = page;
        _slidingTo = -1;
        _wheelQueued = false;
        SetPos(page);
    }

    /// <summary>A frame later, once the pages no longer follow the tracker, the copies start (see _latch).</summary>
    private void StartCopies(int id, Action? then = null)
    {
        AfterFrames(1, () =>
        {
            if (id != _slideId) return;
            _latch.StartAnimation("S", _copySlide);
            _latch.StartAnimation("T", _copyTracker);
            then?.Invoke();
        });
    }

    /// <summary>
    /// A press: the pages stop where they are on screen, also mid-slide or mid-swipe, and from then
    /// on show that place plus the drag. Returns the page the press started on.
    /// </summary>
    private int HoldPages()
    {
        if (_m.W <= 0) return _page;
        // Resting and showing the tracker: its position is exactly where the pages are.
        bool exact = _following && !_trackerBusy;
        float at = (float)(ShownPos() * _m.W);
        int startPage = Math.Clamp((int)Math.Round(at / _m.W), 0, LastPage);
        int id = ++_slideId;
        _held = true;
        _following = false;
        _slideShown = false;
        _slidingTo = -1;
        _wheelQueued = false;
        _heldAt = at;
        _heldExact = exact;
        _heldD = 0;
        _probeRequest = -1;
        SetHeldBounds(startPage);
        _latch.InsertScalar("D", 0);
        _view.StartAnimation("X", _press);
        StartCopies(id, () =>
        {
            if (!_held || _heldExact) return;
            // Mid-motion, Launchpad only estimated the place: the tracker is sent there (it holds
            // the place exactly, as long as the drag hasn't reached a bound) and reports it.
            _trackerAlong = false;
            _probeRequest = _tracker.TryUpdatePositionWithAnimation(_probe);
        });
        return startPage;
    }

    /// <summary>
    /// The drag may take the held pages at most one page either way from where the press started.
    /// Past the first or the last page they stretch a little instead of stopping dead (see <see cref="Stretched"/>).
    /// </summary>
    private void SetHeldBounds(int startPage)
    {
        float end = (float)(LastPage * _m.W), room = (float)StretchMost;
        _hardLo = (float)(Math.Max(0, startPage - 1) * _m.W);
        _hardHi = (float)(Math.Min(LastPage, startPage + 1) * _m.W);
        _heldLo = _hardLo <= 0 ? -room : _hardLo;
        _heldHi = _hardHi >= end ? end + room : _hardHi;
        _latch.InsertScalar("Lo", _heldLo);
        _latch.InsertScalar("Hi", _heldHi);
    }

    /// <summary>How far the pages can stretch past the first or last page: 8% of a page.</summary>
    private double StretchMost => _m.W * 0.08;

    /// <summary>Dragged <paramref name="past"/> pixels beyond the strip's end, the pages go half as far at first, and never more than <see cref="StretchMost"/>.</summary>
    private double Stretched(double past) => StretchMost * (1 - Math.Exp(-past / (2 * StretchMost)));

    /// <summary>The tracker reported exactly where the press held the pages.</summary>
    private void HeldPlaceKnown(float at)
    {
        _probeRequest = -1;
        _heldAt = at;
        _heldExact = true;
        if (_swipe is { } s)
        {
            if (!s.Moving)
            {
                s.StartPage = Math.Clamp((int)Math.Round(at / _m.W), 0, LastPage);
                SetHeldBounds(s.StartPage);
            }
            DragHeld(s.Offset);
        }
    }

    /// <summary>The pointer has dragged the held pages by <paramref name="offset"/> pixels.</summary>
    private void DragHeld(double offset)
    {
        if (!_held || _m.W <= 0) return;
        double want = _heldAt + offset, end = LastPage * _m.W, shown;
        // (The limits are kept as floats: within half a pixel is at the end.)
        if (want < 0 && _hardLo <= 0.5) shown = -Stretched(-want);
        else if (want > end && _hardHi >= end - 0.5) shown = end + Stretched(want - end);
        else shown = Math.Clamp(want, _hardLo, _hardHi);
        _heldD = (float)(shown - _heldAt);
        _latch.InsertScalar("D", _heldD);
        _followPos = ShownPos();
        ShowDot((int)Math.Round(_followPos));
    }

    private void UpdateDots()
    {
        int count = _pages.Count;
        while (_dots.Children.Count < count)
        {
            int index = _dots.Children.Count;
            // An 8 px dot inside a larger target, so it is easy to click.
            Grid target = new() { Width = 20, Height = 20, Background = PadBrushes.Clear, Tag = "solid" };
            target.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = PadBrushes.Text });
            target.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                GoToPage(index);
            };
            _dots.Children.Add(target);
        }
        while (_dots.Children.Count > count) _dots.Children.RemoveAt(_dots.Children.Count - 1);
        _shownDot = -1;
        ShowDot((int)Math.Round(CurrentPos()));
        UpdateTrackerBounds();
    }

    /// <summary>The dot of the page in view is white, the others white at 40%; they fade into place in 150 ms.</summary>
    private void ShowDot(int index)
    {
        index = Math.Clamp(index, 0, Math.Max(0, _dots.Children.Count - 1));
        if (index == _shownDot) return;
        bool fade = _shownDot >= 0 && IsOpen;
        _shownDot = index;
        for (int i = 0; i < _dots.Children.Count; i++)
            Motion2.Fade(((Grid)_dots.Children[i]).Children[0], i == index ? 1 : 0.4f, fade ? 150 : 0);
    }

    /// <summary>
    /// The mouse wheel: a whole notch (120) is one page. Smaller steps come from smooth wheels and
    /// touchpads that aren't precision ones: sideways the page follows, up and down one swipe turns one page.
    /// </summary>
    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        InputSeen();
        if (e.Handled) return;
        if (_openFolder != null || _resultsShown || Editing || _drag != null || _swipe != null || _m.W <= 0) return;
        PointerPointProperties props = e.GetCurrentPoint(_root).Properties;
        int delta = props.MouseWheelDelta;
        if (delta == 0) return;
        e.Handled = true;
        bool sideways = props.IsHorizontalMouseWheel;
        // Towards the next page: scrolling right, or scrolling down.
        int towardNext = sideways ? delta : -delta;
        if (_glide == null && delta % 120 == 0)
        {
            WheelNotch(towardNext > 0 ? 1 : -1);
            return;
        }
        Glide g = _glide ??= StartGlide();
        if (sideways) g.SumX += towardNext;
        else g.SumY += towardNext;
        if (g.Axis == 0)
        {
            if (Math.Abs(g.SumX) >= 8 && Math.Abs(g.SumX) >= Math.Abs(g.SumY)) g.Axis = 1;
            else if (Math.Abs(g.SumY) >= 8) g.Axis = 2;
        }
        if (g.Axis == 1) SetPos(FollowPos(g.StartPos, g.StartPage, g.SumX / _m.W));
        else if (g.Axis == 2 && !g.Turned && Math.Abs(g.SumY) >= 60)
        {
            g.Turned = true;
            SlideTo(_page + Math.Sign(g.SumY));
        }
        _glideQuiet!.Stop();
        _glideQuiet.Start();
    }

    /// <summary>One notch, one page, with at most one more waiting while a page slides.</summary>
    private void WheelNotch(int step)
    {
        if (_slidingTo >= 0)
        {
            if (_wheelQueued) return;
            _wheelQueued = true;
        }
        SlideTo(_page + step);
    }

    private Glide StartGlide()
    {
        if (_glideQuiet == null)
        {
            _glideQuiet = DispatcherQueue.CreateTimer();
            _glideQuiet.Interval = TimeSpan.FromMilliseconds(90);
            _glideQuiet.IsRepeating = false;
            _glideQuiet.OnTick(t =>
            {
                t.Stop();
                EndGlide();
            });
        }
        Follow(blend: true);
        double pos = CurrentPos();
        _followPos = pos;
        return new Glide { StartPos = pos, StartPage = (int)Math.Round(pos) };
    }

    /// <summary>The fingers lifted: settle on a page, the next one past 15% of the way.</summary>
    private void EndGlide()
    {
        Glide? g = _glide;
        _glide = null;
        if (g == null || g.Axis != 1) return;
        Settle(g.StartPage, _followPos, 0);
    }

    /// <summary>Where the strip goes when it follows by <paramref name="pages"/>: at most one page from where it started.</summary>
    private double FollowPos(double startPos, int startPage, double pages) =>
        Math.Clamp(startPos + pages, Math.Max(0, startPage - 1), Math.Min(LastPage, startPage + 1));

    /// <summary>
    /// The mouse or a finger pressed the grid: the pages stop where they are, also mid-slide
    /// (<paramref name="caught"/>), and a drag moves them from exactly there.
    /// </summary>
    private void BeginSwipe(PointerRoutedEventArgs e, bool caught)
    {
        _glide = null;
        int startPage = HoldPages();
        _followPos = ShownPos();
        _swipe = new Swipe { StartX = e.GetCurrentPoint(_root).Position.X, StartPage = startPage, Caught = caught };
        _root.CapturePointer(e.Pointer);
    }

    private void SwipeTo(Point p)
    {
        Swipe s = _swipe!;
        double dx = p.X - s.StartX;
        if (!s.Moving)
        {
            if (Math.Abs(dx) < 6) return;
            s.Moving = true;
        }
        long now = NowMs;
        s.Samples.Add((now, p.X));
        // The last 100 ms, oldest first.
        while (now - s.Samples[0].Ms > 100) s.Samples.RemoveAt(0);
        // The pointer moving left brings the next page.
        s.Offset = -dx;
        DragHeld(s.Offset);
    }

    /// <summary>
    /// Let go: a click without moving closes the Launchpad, unless it caught moving pages, which
    /// then settle on the nearest page. A drag carries on at the pointer's speed and settles on a
    /// page by the same rule and the same motion as a touchpad swipe.
    /// </summary>
    private void EndSwipe(Swipe s, bool released)
    {
        if (!s.Moving)
        {
            if (released && !s.Caught) Close();
            else MoveTo((int)Math.Round(ShownPos()), 0, leastStart: 0);
            return;
        }
        long now = NowMs;
        List<(long Ms, double X)> samples = s.Samples;
        // The pointer's speed over its last 80 ms, and from it the strip's in pages per second; the pointer moving left brings the next page.
        int first = 0;
        while (first < samples.Count && now - samples[first].Ms > 80) first++;
        double pointer = samples.Count - first >= 2 && samples[^1].Ms > samples[first].Ms ? (samples[^1].X - samples[first].X) / (samples[^1].Ms - samples[first].Ms) : 0;
        double speed = -pointer * 1000 / _m.W;
        // The settle carries on from where the pointer last put the pages, as if they had kept going since.
        // (A longer wait means the pointer had stopped before letting go.)
        double since = s.Samples.Count > 0 ? (now - s.Samples[^1].Ms) / 1000.0 : 0;
        if (since > 0.02) since = 0;
        Settle(s.StartPage, ShownPos(), speed, since);
    }

    /// <summary>
    /// A swipe that started on <paramref name="startPage"/> was let go at <paramref name="pos"/>,
    /// moving at <paramref name="speed"/> (pages per second): the next page when, carried on by its
    /// speed for 0.15 s, it would be more than 15% of the way there; otherwise back. The strip
    /// carries on from that speed and eases to a stop on the page.
    /// </summary>
    private void Settle(int startPage, double pos, double speed, double ahead = 0, bool trackerLater = false)
    {
        double carried = pos + speed * Carry - startPage;
        int target = startPage + (carried > TurnAt ? 1 : carried < -TurnAt ? -1 : 0);
        MoveTo(target, speed, leastStart: 0, fromMotion: true, ahead: ahead, trackerLater: trackerLater);
    }
}
