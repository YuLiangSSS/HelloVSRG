using Godot;

using System;
using System.Collections.Generic;
using System.Linq;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 延迟校准向导：左侧是节拍测试台，右侧是操作步骤与当前偏移。
/// 玩法不变：跟着节拍点击按钮 / 空格，取中位数写入全局偏移。
/// </summary>
public sealed partial class CalibrationScreen : Screen
{
    private const double IntervalMs = 500.0;
    private const double WarmupMs = 1200.0;

    private AudioStreamPlayer _player = null!;
    private AudioStreamWav _click = null!;

    private bool _running;
    private double _elapsedMs;
    private int _nextTick;
    private readonly List<double> _deltas = new();

    private Label _statusLabel = null!;
    private Label _resultLabel = null!;
    private Label _sampleLabel = null!;
    private PanelContainer _currentOffsetChip = null!;
    private Button _startButton = null!;
    private Button _applyButton = null!;
    private BeatDot _beatDot = null!;
    private Label _offsetLabel = null!;

    private double _dotPulse;

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin(46, 22);
        AddChild(margin);

        var column = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", Ui.Px(11));
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("calib.title"), () => Game.Instance?.GoBack(),
            out var trailing, "HELLOVSRG / LATENCY LAB", 30);
        column.AddChild(header);

        _currentOffsetChip = Ui.MakeChip(CurrentOffsetText(), Ui.Accent, 10);
        _currentOffsetChip.TooltipText = Ui.T("calib.currentOffsetTip");
        trailing.AddChild(_currentOffsetChip);

        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", Ui.Px(12));
        column.AddChild(body);

        body.AddChild(BuildTapStage());
        body.AddChild(BuildGuidePanel());
    }

    private Control BuildTapStage()
    {
        var card = Ui.MakeCard(Ui.Presets.AccentCardBg, Ui.Accent with { A = 0.55f }, 22, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 1.15f;

        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(6));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeKicker("01 / TAP TEST"));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(Ui.MakeMonoLabel("120 BPM / 500 MS", Ui.Fs(9), Ui.TextDim));
        box.AddChild(head);

        var stage = new CenterContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddChild(stage);
        var inner = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        inner.AddThemeConstantOverride("separation", Ui.Px(10));
        stage.AddChild(inner);

        _beatDot = new BeatDot
        {
            CustomMinimumSize = new Vector2(Ui.Px(190), Ui.Px(190)),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
        };
        inner.AddChild(_beatDot);

        _statusLabel = Ui.MakeDisplayLabel(Ui.T("calib.neutral"), Ui.Fs(21), Ui.Text);
        _statusLabel.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(_statusLabel);

        _sampleLabel = Ui.MakeMonoLabel("", Ui.Fs(10), TextDim);
        _sampleLabel.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(_sampleLabel);

        _resultLabel = Ui.MakeMonoLabel("", Ui.Fs(20), Accent);
        _resultLabel.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(_resultLabel);

        var tap = Ui.MakeButton(Ui.T("calib.tap"), OnTap, Ui.Fs(26));
        tap.CustomMinimumSize = new Vector2(Ui.Px(500), Ui.Px(92));
        tap.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        tap.AddThemeStyleboxOverride("normal", Ui.Style(0, new Color("1c0d08"), Ui.Accent with { A = 0.65f }, 1, 0, Ui.Px(24), Ui.Px(18)));
        tap.AddThemeStyleboxOverride("hover", Ui.Style(0, new Color("2b120b"), Ui.Accent, 1, 0, Ui.Px(24), Ui.Px(18)));
        tap.AddThemeStyleboxOverride("pressed", Ui.Style(0, Ui.Accent, Ui.Accent, 1, 0, Ui.Px(24), Ui.Px(18)));
        tap.AddThemeColorOverride("font_pressed_color", Ui.OnAccent);
        inner.AddChild(tap);

        return card;
    }

    private Control BuildGuidePanel()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBg, new Color("3a3329"), 20, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 0.82f;

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Ui.Px(8));
        card.AddChild(box);

        box.AddChild(Ui.MakeSectionTitle(Ui.T("calib.guideTitle"), 16));
        var desc = Ui.MakeLabel(Ui.T("calib.desc"), Ui.Fs(12), TextDim, true);
        box.AddChild(desc);

        box.AddChild(Ui.MakeDivider());
        AddStep(box, "01", Ui.T("calib.step1"));
        AddStep(box, "02", Ui.T("calib.step2"));
        AddStep(box, "03", Ui.T("calib.step3"));

        box.AddChild(Ui.MakeDivider());
        box.AddChild(Ui.MakeMonoLabel(Ui.T("calib.current"), Ui.Fs(9), TextDim));
        _offsetLabel = Ui.MakeMonoLabel($"{Settings.GlobalOffsetMs:+0.0;-0.0;0.0} ms", Ui.Fs(22), Accent);
        box.AddChild(_offsetLabel);

        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        _startButton = Ui.MakePrimaryButton(Ui.T("calib.start"), ToggleRunning, Ui.Fs(15));
        box.AddChild(_startButton);

        _applyButton = Ui.MakeGhostButton(Ui.T("calib.apply"), ApplyOffset, Ui.Fs(13));
        _applyButton.Disabled = true;
        box.AddChild(_applyButton);

        _click = HitSfx.BuildClick(1200f, 0.035f, 0.5f);
        _player = new AudioStreamPlayer { Bus = AudioBuses.Sfx, Stream = _click };
        AddChild(_player);
        return card;
    }

    private static void AddStep(VBoxContainer parent, string index, string text)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(32)) };
        row.AddThemeConstantOverride("separation", Ui.Px(9));
        var no = Ui.MakeMonoLabel(index, Ui.Fs(10), Ui.Accent);
        no.CustomMinimumSize = new Vector2(Ui.Px(24), 0);
        no.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(no);
        var label = Ui.MakeLabel(text, Ui.Fs(12), Ui.Text, true);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(label);
        parent.AddChild(row);
    }

    private void ToggleRunning()
    {
        if (_running)
        {
            StopRunning();
            return;
        }

        _deltas.Clear();
        _elapsedMs = WarmupMs;
        _nextTick = 0;
        _running = true;
        _startButton.Text = Ui.T("calib.stop");
        _statusLabel.Text = Ui.T("calib.neutral");
        _resultLabel.Text = "";
        _applyButton.Disabled = true;
        UpdateSampleLabel();
    }

    private void StopRunning()
    {
        _running = false;
        _startButton.Text = Ui.T("calib.start");
        UpdateResult();
    }

    private void OnTap()
    {
        if (!_running) return;

        double sinceFirst = _elapsedMs - WarmupMs;
        if (sinceFirst < -IntervalMs * 0.75) return;

        double tickIndex = Math.Round(sinceFirst / IntervalMs);
        double expected = WarmupMs + tickIndex * IntervalMs;
        double delta = _elapsedMs - expected;
        if (Math.Abs(delta) > IntervalMs * 0.5) return;

        _deltas.Add(delta);
        _dotPulse = 1.0;
        UpdateSampleLabel();

        if (_deltas.Count >= 8)
        {
            UpdateResult();
            _applyButton.Disabled = false;
        }
    }

    private void UpdateSampleLabel()
    {
        _sampleLabel.Text = Ui.T("calib.samples", _deltas.Count);
    }

    private void UpdateResult()
    {
        if (_deltas.Count == 0)
        {
            _resultLabel.Text = "";
            return;
        }

        var stats = Stats();
        _resultLabel.Text = Ui.T("calib.result", stats.Mean, stats.Median);

        if (_deltas.Count < 8)
            _statusLabel.Text = Ui.T("calib.needMore");
        else
            _statusLabel.Text = Ui.T("calib.ready");
    }

    private readonly struct TapStats
    {
        public readonly double Mean;
        public readonly double Median;
        public TapStats(double mean, double median) { Mean = mean; Median = median; }
    }

    private TapStats Stats()
    {
        if (_deltas.Count == 0) return new TapStats(0, 0);
        var sorted = _deltas.OrderBy(x => x).ToList();
        return new TapStats(_deltas.Average(), sorted[sorted.Count / 2]);
    }

    private void ApplyOffset()
    {
        if (_deltas.Count < 8)
        {
            Game.Instance?.Notify(Ui.T("calib.needMore"), "error");
            return;
        }

        var stats = Stats();
        double suggested = Math.Round(stats.Median, 1);
        double next = Math.Clamp(Settings.GlobalOffsetMs + suggested, Settings.MinOffsetMs, Settings.MaxOffsetMs);
        Settings.SetGlobalOffsetMs(next);
        _offsetLabel.Text = $"{Settings.GlobalOffsetMs:+0.0;-0.0;0.0} ms";
        if (_currentOffsetChip.GetChildCount() > 0 && _currentOffsetChip.GetChild(0) is Label chipLabel)
            chipLabel.Text = CurrentOffsetText();
        Game.Instance?.Notify(Ui.T("calib.applied", suggested), "success", 4.0);
    }

    private static string CurrentOffsetText()
        => Ui.T("calib.currentOffset", Settings.GlobalOffsetMs);

    public override void _Process(double delta)
    {
        _dotPulse = Math.Max(0, _dotPulse - delta * 4.0);
        if (_beatDot != null) _beatDot.Pulse = (float)_dotPulse;

        if (!_running) return;

        _elapsedMs += delta * 1000.0;
        while (WarmupMs + _nextTick * IntervalMs <= _elapsedMs)
        {
            double target = WarmupMs + _nextTick * IntervalMs;
            if (_elapsedMs - target < 120)
            {
                _player.Stop();
                _player.Play();
                if (_beatDot != null) _beatDot.Pulse = 1f;
            }
            _nextTick++;
            if (_nextTick > 100000) break;
        }
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;

        if (key.Keycode is Key.Space)
        {
            OnTap();
            AcceptEvent();
        }
        else if (key.Keycode == Key.Escape)
        {
            Game.Instance?.GoBack();
            AcceptEvent();
        }
    }

    /// <summary>节拍圆盘：同心方环 + 脉冲刻度。</summary>
    private sealed partial class BeatDot : Control
    {
        public float Pulse { get; set; }

        public override void _Draw()
        {
            var center = Size / 2;
            float r = Mathf.Min(Size.X, Size.Y) * 0.34f;
            float glow = r + Ui.Px(26) * Pulse;
            DrawCircle(center, glow, Ui.Accent with { A = 0.035f + 0.08f * Pulse });
            DrawArc(center, r + 8, 0, Mathf.Tau, 48, Ui.Accent with { A = 0.22f }, 1f, true);
            DrawArc(center, r, 0, Mathf.Tau, 64, Ui.Accent with { A = 0.85f }, 2f, true);
            DrawCircle(center, r - 2, new Color("160d09"));
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.Tau / 12f;
                var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                DrawLine(center + d * (r + 16), center + d * (r + (i % 3 == 0 ? 34 : 25)),
                    Ui.Accent with { A = i % 3 == 0 ? 0.7f : 0.3f }, 1.2f, true);
            }
            DrawCircle(center, 4 + 3 * Pulse, Ui.Accent);
        }
    }
}
