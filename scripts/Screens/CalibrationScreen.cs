using Godot;

using System;
using System.Collections.Generic;
using System.Linq;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 延迟校准向导（参考 osu! 的 offset wizard / Interlude 的 calibration）。
///
/// 玩法：开始后节拍器按固定间隔「哒哒」响，玩家跟着点击按钮或按空格。
/// 每次点击记录与最近节拍点的时间差，最后给出平均值与中位数，
/// 一键写入全局偏移。对「总觉得音符偏早/偏晚」的新手是最有用的工具之一。
/// </summary>
public sealed partial class CalibrationScreen : Screen
{
    /// <summary>节拍间隔（毫秒）。120 BPM。</summary>
    private const double IntervalMs = 500.0;

    /// <summary>开始后多久出现第一拍（给玩家准备时间）。</summary>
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
    private Button _startButton = null!;
    private Button _applyButton = null!;
    private Control _beatDot = null!;

    private double _dotPulse;

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 18);
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("calib.title"), () => Game.Instance?.GoBack(), out _, Ui.T("menu.title"));
        column.AddChild(header);

        var desc = Ui.MakeLabel(Ui.T("calib.desc"), 17, TextDim);
        desc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(desc);

        var card = Ui.MakeCard(Ui.Presets.CardBg, Ui.Accent with { A = 0.35f }, 32, 18);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(card);

        var inner = new VBoxContainer();
        inner.AddThemeConstantOverride("separation", 16);
        inner.Alignment = BoxContainer.AlignmentMode.Center;
        card.AddChild(inner);

        // 节拍指示点
        _beatDot = new BeatDot { CustomMinimumSize = new Vector2(120, 120), SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        inner.AddChild(_beatDot);

        _statusLabel = Ui.MakeLabel(Ui.T("calib.neutral"), 20, Ui.Text);
        _statusLabel.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(_statusLabel);

        _sampleLabel = Ui.MakeLabel("", 16, TextDim);
        _sampleLabel.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(_sampleLabel);

        _resultLabel = Ui.MakeLabel("", 24, Accent);
        _resultLabel.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(_resultLabel);

        // 大号点击按钮
        var tap = Ui.MakeButton(Ui.T("calib.tap"), OnTap, 30);
        tap.CustomMinimumSize = new Vector2(520, 110);
        tap.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        inner.AddChild(tap);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 14);
        buttons.Alignment = BoxContainer.AlignmentMode.Center;
        inner.AddChild(buttons);

        _startButton = Ui.MakeButton(Ui.T("calib.start"), ToggleRunning, 18);
        _startButton.CustomMinimumSize = new Vector2(220, 52);
        buttons.AddChild(_startButton);

        _applyButton = Ui.MakeButton(Ui.T("calib.apply"), ApplyOffset, 18);
        _applyButton.CustomMinimumSize = new Vector2(260, 52);
        _applyButton.Disabled = true;
        buttons.AddChild(_applyButton);

        // 音频：每次节拍播一声合成点击
        _click = HitSfx.BuildClick(1200f, 0.035f, 0.5f);
        _player = new AudioStreamPlayer { Bus = AudioBuses.Sfx, Stream = _click };
        AddChild(_player);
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

        // 最近节拍点：把经过时间对间隔取整
        double sinceFirst = _elapsedMs - WarmupMs;
        if (sinceFirst < -IntervalMs * 0.75) return;   // 还没到第一拍

        double tickIndex = Math.Round(sinceFirst / IntervalMs);
        double expected = WarmupMs + tickIndex * IntervalMs;
        double delta = _elapsedMs - expected;

        // 超过半拍说明明显点错，忽略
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

        double avg = _deltas.Average();
        var sorted = _deltas.OrderBy(x => x).ToList();
        double median = sorted[sorted.Count / 2];
        _resultLabel.Text = Ui.T("calib.result", avg, median);

        if (_deltas.Count < 8)
            _statusLabel.Text = Ui.T("calib.needMore");
        else
            _statusLabel.Text = "";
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

        // 用中位数更抗离群点
        var stats = Stats();
        double suggested = Math.Round(stats.Median, 1);
        double next = Math.Clamp(Settings.GlobalOffsetMs + suggested, Settings.MinOffsetMs, Settings.MaxOffsetMs);
        Settings.SetGlobalOffsetMs(next);
        Game.Instance?.Notify(Ui.T("calib.applied", suggested), "success", 4.0);
    }

    public override void _Process(double delta)
    {
        _dotPulse = Math.Max(0, _dotPulse - delta * 4.0);
        if (_beatDot != null) _beatDot.Modulate = new Color(1, 1, 1, 1).Lerp(new Color(1, 1, 1, 0.55f), (float)_dotPulse * 0.0f);

        if (!_running) return;

        _elapsedMs += delta * 1000.0;

        // 播放所有已到点的节拍（一帧可能跨过多个间隔）
        while (WarmupMs + _nextTick * IntervalMs <= _elapsedMs)
        {
            double target = WarmupMs + _nextTick * IntervalMs;
            // 只在接近时播放，避免卡顿后一次补放很多声
            if (_elapsedMs - target < 120)
            {
                _player.Stop();
                _player.Play();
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

    /// <summary>节拍闪烁圆点。</summary>
    private sealed partial class BeatDot : Control
    {
        public override void _Draw()
        {
            var center = Size / 2;
            float r = Math.Min(Size.X, Size.Y) * 0.38f;
            DrawCircle(center, r + 10, Ui.Accent with { A = 0.08f });
            DrawCircle(center, r, Ui.Accent with { A = 0.22f });
            DrawArc(center, r - 1, 0, Mathf.Tau, 48, Ui.Accent with { A = 0.8f }, 3f, true);
        }
    }
}
