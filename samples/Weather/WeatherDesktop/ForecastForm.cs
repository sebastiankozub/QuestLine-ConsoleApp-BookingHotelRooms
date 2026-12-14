using Commandeer.Console;

namespace WeatherDesktop;

/// <summary>
/// The weather desktop window: a line typed in the text box (Enter or Run) goes to an embedded
/// <see cref="ICommandSession"/>, and every outcome comes back through an <see cref="EventSink"/>. The log lists each
/// outcome with <see cref="OutcomeLog"/>, and a forecast is drawn by <see cref="ForecastChart"/>; a failure or
/// another value leaves the chart as it is.
/// </summary>
/// <param name="args">The command line, passed to <see cref="CommandeerApp.CreateBuilder"/>.</param>
internal sealed class ForecastForm(string[] args) : Form
{
    private readonly TextBox _input = new()
    {
        Dock = DockStyle.Fill,
        Enabled = false,
        AutoCompleteMode = AutoCompleteMode.SuggestAppend,
        AutoCompleteSource = AutoCompleteSource.CustomSource,
        PlaceholderText = "Forecast(Oslo, 3)",
    };

    private readonly Button _run = new() { Text = "Run", Dock = DockStyle.Right, Enabled = false };
    private readonly ListBox _log = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    private readonly ForecastChart _chart = new() { Dock = DockStyle.Fill };

    private ICommandSession? _session;
    private Task<ICommandSession>? _starting;
    private Task? _closing;
    private bool _running;

    /// <summary>Lays out the input row above the chart, with the log to its right.</summary>
    protected override void OnLoad(EventArgs e)
    {
        Text = "Weather (Commandeer)";
        ClientSize = new Size(1100, 600);
        MinimumSize = new Size(600, 400);

        var inputRow = new Panel { Dock = DockStyle.Top, Height = _input.PreferredHeight + 8, Padding = new Padding(4) };
        inputRow.Controls.Add(_input);
        inputRow.Controls.Add(_run);

        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2 };
        split.Panel1.Controls.Add(_chart);
        split.Panel2.Controls.Add(_log);

        Controls.Add(split);
        Controls.Add(inputRow);
        split.SplitterDistance = Math.Max(split.Panel1MinSize, ClientSize.Width - 360);

        _input.KeyDown += Input_KeyDown;
        _run.Click += async (_, _) => await RunAsync();

        base.OnLoad(e);
        StartSession();
    }

    /// <summary>
    /// Builds the session with the weather requests and an event output, then turns the input on. If it cannot be
    /// built (a bad declaration, or any other startup fault), the error is shown and the window closes.
    /// </summary>
    private async void StartSession()
    {
        _starting = BuildSessionAsync();
        ICommandSession session;
        try
        {
            session = await _starting;
        }
        catch (Exception ex)
        {
            if (_closing is null)
            {
                MessageBox.Show(this, ex.Message, "Weather could not start", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
            }

            return;
        }

        if (_closing is not null)
            return;                                                     // closed while starting: DisposeSessionAsync has it

        _session = session;
        _input.AutoCompleteCustomSource.AddRange(Completions.From(session.Commands));
        _input.Enabled = _run.Enabled = true;
        _input.Focus();
    }

    /// <summary>
    /// The session of <see cref="WeatherDesktopApp.Create"/>, its outcomes going to <see cref="Show"/>; no console.
    /// Built on the UI thread, so lines from a terminal (<c>-r</c>) run there too and are shown like typed ones. That
    /// holds because <see cref="StartSession"/> calls this synchronously from <see cref="OnLoad"/>, and the framework
    /// captures <see cref="SynchronizationContext.Current"/> before its first await (<c>CommandeerApp.StartAsync</c>);
    /// <c>DrivenFromTerminalTests.Remote_line_runs_on_the_forms_ui_thread</c> checks it.
    /// </summary>
    /// <returns>The open session.</returns>
    private async Task<ICommandSession> BuildSessionAsync()
    {
        var (app, output) = WeatherDesktopApp.Create(args);
        output.Written += Show;                                         // called on the UI thread

        return await app.BuildSessionAsync(WeatherDesktopApp.Requests);
    }

    /// <summary>
    /// Enter runs the line, like the Run button, without the system beep. A line that ends with an opening
    /// parenthesis is a name just taken from auto-complete (Enter accepts the suggestion and also arrives here), so
    /// it stays in the box for the arguments to be typed.
    /// </summary>
    private async void Input_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter)
            return;

        e.SuppressKeyPress = true;
        if (_input.Text.TrimEnd().EndsWith('('))
        {
            _input.SelectionStart = _input.TextLength;
            return;
        }

        await RunAsync();
    }

    /// <summary>
    /// Runs the text box's line in the session, one line at a time; the outcome arrives in <see cref="Show"/>. The box
    /// is cleared once the line has run, so the next one can be typed.
    /// </summary>
    private async Task RunAsync()
    {
        if (_running || _session is not { IsClosed: false } session || string.IsNullOrWhiteSpace(_input.Text))
            return;

        _running = true;
        _input.Enabled = _run.Enabled = false;
        try
        {
            await session.ExecuteAsync(_input.Text);
            if (!IsDisposed)
                _input.Clear();
        }
        finally
        {
            _running = false;
            if (!session.IsClosed && !IsDisposed)
            {
                _input.Enabled = _run.Enabled = true;
                _input.Focus();
            }
        }
    }

    /// <summary>
    /// Every outcome the session passes on: logged, drawn when it is a forecast, and the window closes after
    /// <c>Exit()</c>. Called on the UI thread, inside the running line, so it must not await the session.
    /// </summary>
    /// <param name="outcome">The outcome of the line that just ran.</param>
    private void Show(SessionOutcome outcome)
    {
        _log.TopIndex = _log.Items.Add(OutcomeLog.Line(outcome));

        if (ForecastChartModel.TryFrom(outcome) is { } model)
            _chart.Show(model);

        if (outcome.Kind == OutcomeKind.Exit)
            BeginInvoke(Close);                                         // after the line has finished
    }

    /// <summary>
    /// Disposes the session once before the window goes: every close is put off until the running line, if any, has
    /// finished and the services are disposed (a session still being built is awaited first), then the window closes
    /// for real. A second close while that runs is cancelled too.
    /// </summary>
    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel || _closing is { IsCompleted: true })
            return;

        e.Cancel = true;
        if (_closing is not null)
            return;                                                     // already disposing; that close finishes it

        _closing = DisposeSessionAsync();
        await _closing;
        Close();
    }

    /// <summary>Turns the input off and disposes the session, waiting for one that is still being built.</summary>
    private async Task DisposeSessionAsync()
    {
        _input.Enabled = _run.Enabled = false;

        var session = _session;
        _session = null;
        if (session is null && _starting is not null)
        {
            try
            {
                session = await _starting;
            }
            catch (Exception)
            {
                // a session that failed to build has nothing to dispose; StartSession reports the error
            }
        }

        if (session is not null)
            await session.DisposeAsync();
    }
}
