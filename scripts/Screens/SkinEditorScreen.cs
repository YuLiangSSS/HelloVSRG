using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 皮肤编辑器（核心项版）。参考 YAVSRG 的 Noteskin 编辑页：
/// 左侧参数列表，右侧实时预览，改动即时生效并写回皮肤目录。
///
/// 重点参数是「长条缩尾」（HoldNoteTrim）：单位是列宽比例，
/// 用来把长条的尾巴往回缩，做出各种面条观感。
/// </summary>
public sealed partial class SkinEditorScreen : Screen
{

    /// <summary>有自定义返回回调就用它，否则走导航栈。</summary>
    protected override void Back()
    {
        if (OnBack != null) { OnBack(); return; }
        base.Back();
    }
    public Action? OnBack { get; set; }

    private SkinInfo? _skin;
    private SkinTuning _tuning = new();

    private VBoxContainer _paramBox = null!;
    private HoldPreview _preview = null!;
    private Label _statusLabel = null!;
    private double _statusTimer;

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 14);
        margin.AddChild(column);

        // 顶栏
        var header = new HBoxContainer { CustomMinimumSize = new Vector2(0, 52) };
        header.AddThemeConstantOverride("separation", 14);
        column.AddChild(header);

        var back = Ui.MakeButton(Ui.T("common.back"), () => Back(), 17);
        back.CustomMinimumSize = new Vector2(130, 46);
        header.AddChild(back);

        header.AddChild(Ui.MakeLabel(Ui.T("skin.editorTitle"), 28, Colors.White));

        // HUD 编辑器入口（HUD 与音符皮肤同属一个皮肤体系，从这里进更有逻辑）
        var hudBtn = Ui.MakeButton(Ui.T("hud.editorTitle"), () =>
            Game.Instance?.ShowHudEditor(), 15);
        hudBtn.CustomMinimumSize = new Vector2(0, 44);
        header.AddChild(hudBtn);

        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _statusLabel = Ui.MakeLabel("", 15, Accent);
        _statusLabel.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(_statusLabel);

        // 主体：左参数 + 右预览
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 22);
        column.AddChild(body);

        var leftPanel = Ui.MakePanel();
        leftPanel.CustomMinimumSize = new Vector2(520, 0);
        leftPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(leftPanel);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        leftPanel.AddChild(scroll);

        _paramBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _paramBox.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(_paramBox);

        var rightPanel = Ui.MakePanel();
        rightPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        rightPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(rightPanel);

        var rightBox = new VBoxContainer();
        rightBox.AddThemeConstantOverride("separation", 8);
        rightPanel.AddChild(rightBox);

        rightBox.AddChild(Ui.MakeLabel(Ui.T("skin.preview"), 16, Accent));

        _preview = new HoldPreview { SizeFlagsVertical = SizeFlags.ExpandFill };
        rightBox.AddChild(_preview);

        LoadTarget();
    }

    private void LoadTarget()
    {
        _skin = Settings.ResolveSkin();
        if (_skin.IsDefault)
        {
            BuildNoSkinNotice();
            return;
        }

        _tuning = SkinTuning.Load(_skin);
        BuildParams();
        _preview.SetTuning(_skin, _tuning);
    }

    private void BuildNoSkinNotice()
    {
        foreach (var c in _paramBox.GetChildren()) { _paramBox.RemoveChild(c); c.QueueFree(); }

        var hint = Ui.MakeLabel(Ui.T("skin.noSkin"), 17, TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(hint);
    }

    private void BuildParams()
    {
        foreach (var c in _paramBox.GetChildren()) { _paramBox.RemoveChild(c); c.QueueFree(); }

        var title = Ui.MakeLabel(_skin!.DisplayName, 20, Colors.White);
        _paramBox.AddChild(title);

        var scope = Ui.MakeLabel(Ui.T("skin.scope"), 13, TextDim);
        scope.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(scope);

        _paramBox.AddChild(Ui.Spacer(6));

        // 长条缩尾（重点参数）
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.holdTrim"),
            -1.0, 2.0, 0.05, _tuning.HoldTrim,
            v => { _tuning.HoldTrim = (float)v; ApplyAndPreview(); }));

        var note = Ui.MakeLabel(Ui.T("skin.holdTrimNote"), 13, TextDim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(note);

        _paramBox.AddChild(Ui.Spacer(8));

        // ---- 面尾拼接渲染 ----
        _paramBox.AddChild(Ui.MakeLabel(Ui.T("skin.tailSection"), 18, Ui.Accent));
        _paramBox.AddChild(Ui.Spacer(4));

        var alignToggle = new CheckBox
        {
            Text = Ui.T("skin.alignTail"),
            ButtonPressed = _tuning.AlignHoldTail,
        };
        alignToggle.Toggled += on => { _tuning.AlignHoldTail = on; ApplyAndPreview(); };
        _paramBox.AddChild(alignToggle);

        var alignNote = Ui.MakeLabel(Ui.T("skin.alignTailNote"), 13, TextDim);
        alignNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(alignNote);

        // 对齐微调
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.tailOffset"),
            -60.0, 60.0, 1.0, _tuning.HoldTailOffset,
            v => { _tuning.HoldTailOffset = (float)v; ApplyAndPreview(); }));

        // 贴图留白诊断：把当前面尾图的实际透明边告诉玩家
        var diag = Ui.MakeLabel(TailDiagnosticsText(), 13, TextDim);
        diag.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(diag);

        _paramBox.AddChild(Ui.Spacer(10));

        // 列宽比例
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.columnWidth"),
            0.5, 2.0, 0.05, _tuning.ColumnWidthScale,
            v => { _tuning.ColumnWidthScale = (float)v; ApplyAndPreview(); }));

        // 列间距
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.columnSpacing"),
            0.0, 2.0, 0.05, _tuning.ColumnSpacingScale,
            v => { _tuning.ColumnSpacingScale = (float)v; ApplyAndPreview(); }));

        // 判定线位置
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.judgeLine"),
            0.5, 0.98, 0.01, _tuning.JudgeLineRatio,
            v => { _tuning.JudgeLineRatio = (float)v; ApplyAndPreview(); }));

        // 音符高度
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.noteHeight"),
            0.5, 2.0, 0.05, _tuning.NoteHeightScale,
            v => { _tuning.NoteHeightScale = (float)v; ApplyAndPreview(); }));

        _paramBox.AddChild(Ui.Spacer(10));

        var reset = Ui.MakeButton(Ui.T("skin.resetAll"), () =>
        {
            _tuning = new SkinTuning();
            SkinTuning.Save(_skin!, _tuning);
            BuildParams();
            _preview.SetTuning(_skin!, _tuning);
            SetStatus(Ui.T("skin.saved"));
        }, 16);
        reset.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _paramBox.AddChild(reset);
    }

    /// <summary>一行参数：标题 + 滑条 + 数值。</summary>
    private Control SliderRow(string title, double min, double max, double step,
        float initial, Action<double> onChange)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) };
        row.AddThemeConstantOverride("separation", 12);

        var label = Ui.MakeLabel(title, 16, Ui.Text);
        label.CustomMinimumSize = new Vector2(150, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var slider = new ValueSlider
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            CustomMinimumSize = new Vector2(240, 30),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        slider.SetValueSilent(initial);
        row.AddChild(slider);

        var value = Ui.MakeLabel($"{initial:0.00}", 15, Accent);
        value.CustomMinimumSize = new Vector2(64, 0);
        value.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(value);

        slider.ValueChanged += v =>
        {
            value.Text = $"{v:0.00}";
            onChange(v);
        };

        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        return row;
    }

    /// <summary>
    /// 面尾贴图的留白诊断：把实际透明边显示出来，
    /// 让玩家知道开拼接对齐后会自动怎么处理。
    /// </summary>
    private string TailDiagnosticsText()
    {
        if (_skin == null || _skin.IsDefault) return "";

        var assets = ManiaSkinAssets.Build(_skin, 4);
        var tail = assets.NoteTail.Length > 0 ? assets.NoteTail[0] : null;
        if (tail == null) return Ui.T("skin.tailNoImage");

        return Ui.T("skin.tailDiagnostics",
            $"{tail.DisplayWidth:0}x{tail.DisplayHeight:0}",
            $"{tail.OpaqueTop:0.#}", $"{tail.OpaqueBottom:0.#}",
            $"{tail.OpaqueWidth:0.#}", $"{tail.OpaqueHeight:0.#}");
    }

    private void ApplyAndPreview()
    {
        if (_skin == null || _skin.IsDefault) return;
        SkinTuning.Save(_skin, _tuning);
        _preview.SetTuning(_skin, _tuning);
        SetStatus(Ui.T("skin.saved"));
    }

    private void SetStatus(string message)
    {
        _statusLabel.Text = message;
        _statusTimer = 2.0;
    }

    public override void _Process(double delta)
    {
        if (_statusTimer <= 0) return;
        _statusTimer -= delta;
        if (_statusTimer <= 0) _statusLabel.Text = "";
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;
        if (key.Keycode == Key.Escape)
        {
            Back();
            AcceptEvent();
        }
    }

    // ---------- 预览 ----------

    /// <summary>
    /// 长条预览：并排画「正常 / 缩尾后 / 下滚」三根长条，
    /// 参数一改立刻重绘，能直观看出缩尾效果（对齐 YAVSRG 的三向预览做法）。
    /// </summary>
    private sealed partial class HoldPreview : Control
    {
        private SkinInfo? _skin;
        private SkinTuning _tuning = new();

        public void SetTuning(SkinInfo skin, SkinTuning tuning)
        {
            _skin = skin;
            _tuning = tuning;
            QueueRedraw();
        }

        public override void _Draw()
        {
            var size = Size;
            DrawRect(new Rect2(Vector2.Zero, size), new Color(0.03f, 0.04f, 0.06f, 0.9f));

            float colWidth = size.X / 4f;
            string[] titles =
            {
                Ui.T("skin.previewNone"),
                Ui.T("skin.previewTrim"),
                Ui.T("skin.previewDown"),
                Ui.T("skin.previewTail"),
            };

            for (int i = 0; i < 4; i++)
            {
                float cx = colWidth * (i + 0.5f);
                DrawColumn(cx, size.Y, i, titles[i]);
            }
        }

        private void DrawColumn(float cx, float height, int mode, string title)
        {
            var font = GetThemeDefaultFont();
            float laneWidth = Math.Min(colWidthSafe() * 0.5f, 90f);
            float left = cx - laneWidth * 0.5f;

            // 轨道底
            DrawRect(new Rect2(left, 40, laneWidth, height - 80), new Color(0.06f, 0.07f, 0.09f, 1f));

            // 判定线
            float judgeY = 40 + (height - 80) * _tuning.JudgeLineRatio;
            DrawRect(new Rect2(left, judgeY - 1, laneWidth, 2), new Color(1, 1, 1, 0.7f));

            // 长条：取一个固定长度便于对比
            float noteHeight = 18f * _tuning.NoteHeightScale;
            float holdLength = (height - 80) * 0.42f;

            float trim = laneWidth * _tuning.HoldTrim;
            // 正常 / 缩尾 两种模式都按上滚画；第三种模拟下滚
            float headY = mode == 2 ? judgeY - holdLength : judgeY;
            float tailY = headY - holdLength + (mode == 1 ? trim : 0);

            // 尾巴不能越过头部太多
            if (mode == 1 && tailY > headY - noteHeight) tailY = headY - noteHeight * 0.5f;

            var bodyColor = new Color(0.37f, 0.55f, 0.72f, 0.92f);
            var headColor = new Color(0.58f, 0.73f, 0.86f, 1f);

            float top = Math.Min(tailY, headY);
            float bottom = Math.Max(tailY, headY);

            // 长条体
            if (bottom - top > 1)
                DrawRect(new Rect2(left + laneWidth * 0.12f, top, laneWidth * 0.76f, bottom - top), bodyColor);

            // 头
            DrawRect(new Rect2(left, headY - noteHeight * 0.5f, laneWidth, noteHeight), headColor);

            // 尾
            if (mode == 3)
            {
                // 第 4 列：演示面尾对齐。
                // 画一条虚线表示尾巴末端，再画贴图矩形，体现「自动对齐」把内容贴到末端
                float tailTop = tailY - noteHeight * 1.6f;
                var tailRect = new Rect2(left, tailTop, laneWidth, noteHeight * 1.6f);

                if (_tuning.AlignHoldTail)
                {
                    // 对齐：贴图内容紧贴尾巴末端
                    DrawRect(new Rect2(left + laneWidth * 0.1f, tailY - noteHeight,
                        laneWidth * 0.8f, noteHeight), headColor with { A = 0.85f });
                }
                else
                {
                    // 不对齐：整张图居中，可能露出错位
                    DrawRect(new Rect2(left + laneWidth * 0.1f, tailTop + noteHeight * 0.3f,
                        laneWidth * 0.8f, noteHeight), headColor with { A = 0.55f });
                }

                // 尾巴末端参考线
                DrawRect(new Rect2(left + laneWidth * 0.04f, tailY - 1, laneWidth * 0.92f, 2),
                    new Color(1f, 0.4f, 0.4f, 0.8f));

                if (font != null)
                {
                    string tag = _tuning.AlignHoldTail ? Ui.T("skin.alignOn") : Ui.T("skin.alignOff");
                    DrawString(font, new Vector2(left, height - 38), tag,
                        HorizontalAlignment.Center, laneWidth, 12,
                        _tuning.AlignHoldTail ? new Color(0.4f, 1f, 0.6f) : new Color(1f, 0.5f, 0.5f));

                    string off = $"{_tuning.HoldTailOffset:+0;-0;0}px";
                    DrawString(font, new Vector2(left, height - 22), off,
                        HorizontalAlignment.Center, laneWidth, 11, new Color(1, 1, 1, 0.45f));
                }

                return;
            }

            // 尾（用一条亮边表示）
            DrawRect(new Rect2(left + laneWidth * 0.06f, tailY - 2, laneWidth * 0.88f, 4),
                new Color(0.75f, 0.88f, 1f, 0.9f));

            if (font != null)
            {
                DrawString(font, new Vector2(left, 26), title,
                    HorizontalAlignment.Center, laneWidth, 14, new Color(1, 1, 1, 0.7f));

                string info = mode == 1 ? $"{_tuning.HoldTrim:+0.00;-0.00;0.00}" : "";
                if (info.Length > 0)
                    DrawString(font, new Vector2(left, height - 20), info,
                        HorizontalAlignment.Center, laneWidth, 13, new Color(1, 1, 1, 0.5f));
            }
        }

        private float colWidthSafe() => Size.X / 4f;
    }
}