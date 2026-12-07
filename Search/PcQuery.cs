using Launchpad.Model;
using Launchpad.Pad;
using Microsoft.UI.Dispatching;
using PersonalApps;

namespace Launchpad.Search;

/// <summary>
/// This PC asked of Everything for what was typed, for the Launchpad's search field and the search bar
/// alike: from two letters or one Chinese character, as soon as the text changes. A stopped Everything
/// is started and asked once its window is there; a busy or loading one is asked again for up to 30 s;
/// an answer for text that has changed since is dropped. Used on the window thread only.
/// </summary>
internal sealed class PcQuery
{
    private readonly DispatcherQueue _ui;
    private readonly Func<Settings> _settings;
    private readonly Func<IReadOnlySet<string>?> _above;
    private readonly string _name;
    private readonly bool _bar;
    private DispatcherQueueTimer? _timer;
    private string _text = "";
    /// <summary>When the text changed (milliseconds since Windows started), and how long Everything had loaded by then: for the log.</summary>
    private long _askedAt, _loadingBefore;

    /// <param name="above">What the caller already shows above, left out of the rows.</param>
    /// <param name="name">Who asks, for the log.</param>
    /// <param name="bar">The search bar asks: files no one opens by hand are left out (see <see cref="Places.Never"/>).</param>
    public PcQuery(DispatcherQueue ui, Func<Settings> settings, Func<IReadOnlySet<string>?> above, string name, bool bar = false)
    {
        _bar = bar;
        _ui = ui;
        _settings = settings;
        _above = above;
        _name = name;
    }

    /// <summary>Goes up with every new text: a search whose number is no longer this one is out of date.</summary>
    public int Version { get; private set; }

    /// <summary>Asked, and not answered yet.</summary>
    public bool Running { get; private set; }

    /// <summary>
    /// What came back, on the window thread. The state is null when there is nothing to ask (too short,
    /// or This PC is off); "Loading" while it takes over 0.4 s (the rows before may stay); "" with the
    /// rows; or why there are none: "NotInstalled", "NotRunning", "NotAnswering". Rows only come with "".
    /// </summary>
    public event Action<string?, List<Ranked>?>? Answered;

    /// <summary>The text changed: This PC is asked for it.</summary>
    public void Ask(string text)
    {
        LogGivenUp();
        _askedAt = Environment.TickCount64;
        _loadingBefore = Everything.LoadingMs;
        Queue(text, 0);
    }

    /// <summary>The same text again, after Everything was started by hand.</summary>
    public void Again() => Queue(_text, 0);

    /// <summary>The search went away: whatever is on its way is dropped.</summary>
    public void Stop()
    {
        LogGivenUp();
        Version++;
        Running = false;
        _timer?.Stop();
    }

    /// <summary>For the log: the text changed, or the search went, while This PC had kept Gu waiting.</summary>
    private void LogGivenUp()
    {
        if (Running && Environment.TickCount64 - _askedAt > 1000) Log("given up after");
    }

    private void Log(string what) =>
        FrameLog.Search($"{_name} {what} {Environment.TickCount64 - _askedAt} ms, Everything loading for {Everything.LoadingMs - _loadingBefore} of them{(Everything.IsRunning ? "" : ", not running")}");

    private void Queue(string text, int ms)
    {
        _text = text.Trim();
        int version = ++Version;
        _timer?.Stop();
        bool wanted = _settings().ThisPc && (_text.Length >= 2 || _text.Any(NameKey.IsChinese));
        if (!wanted)
        {
            Running = false;
            Answered?.Invoke(null, null);
            return;
        }
        Running = true;
        string asked = _text;
        DispatcherQueueTimer timer = _ui.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(ms);
        timer.IsRepeating = false;
        timer.OnTick(t =>
        {
            t.Stop();
            Run(asked, version);
        });
        timer.Start();
        _timer = timer;
    }

    private async void Run(string text, int version)
    {
        if (version != Version) return;
        try
        {
            if (!Everything.IsRunning)
            {
                // Launchpad starts Everything itself and asks again once its window is there.
                if (Everything.EnsureRunning())
                {
                    Answered?.Invoke("Loading", null);
                    Queue(text, 150);
                    return;
                }
                Running = false;
                Log("not answered after");
                Answered?.Invoke(Everything.ExePath() == null ? "NotInstalled" : "NotRunning", null);
                return;
            }
            Task<List<Ranked>?> search = Ranker.SearchAsync(text, _settings(), () => version != Version, _above(), bar: _bar);
            // Rows of the text before stay until the new ones come, but not for long: a line says it works.
            if (await Task.WhenAny(search, Task.Delay(400)) != search && version == Version) Answered?.Invoke("Loading", null);
            List<Ranked>? found = await search;
            if (version != Version) return;
            if (found == null && !Everything.Refused && Everything.IsRunning && Environment.TickCount64 - _askedAt < 30_000)
            {
                // Busy, or started again meanwhile: asked again until it answers.
                Answered?.Invoke("Loading", null);
                Queue(text, 500);
                return;
            }
            Running = false;
            if (found == null)
            {
                Log("not answered after");
                Answered?.Invoke(Everything.Refused ? "NotAnswering" : "NotRunning", null);
                return;
            }
            if (Environment.TickCount64 - _askedAt > 500) Log("answered after");
            Answered?.Invoke("", found);
        }
        catch (Exception e)
        {
            ThisApp.Log($"{_name}: {e}");
            if (version != Version) return;
            Running = false;
            Answered?.Invoke("NotRunning", null);
        }
    }
}
