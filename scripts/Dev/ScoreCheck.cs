using Godot;
using System;
using System.IO;

namespace HelloVSRG.Dev;

/// <summary>临时自检：向 ScoreStore 提交假成绩，然后截图选歌界面验证 ★ 显示与最佳逻辑。</summary>
public sealed partial class ScoreCheck : Node
{
    public override async void _Ready()
    {
        string outDir = OS.GetEnvironment("SHOT_OUT");
        if (string.IsNullOrEmpty(outDir)) outDir = Path.Combine(Path.GetTempPath(), "hvsrg_scorecheck");
        Directory.CreateDirectory(outDir);

        var main = GD.Load<PackedScene>("res://scenes/Main.tscn").Instantiate();
        AddChild(main);
        await Frames(4);

        var songs = Core.ChartLibrary.Scan();
        if (songs.Count > 0 && songs[0].Charts.Count > 0)
        {
            var chart = songs[0].Charts[0];
            // 两条真实成绩（非回放）
            Core.ScoreStore.Submit(chart.ChartPath, new Core.ScoreRecord
            {
                Score = 900000, Accuracy = 0.92, MaxCombo = 300,
                JudgeSetId = chart.OverallDifficulty.ToString(),
            });
            Core.ScoreStore.Submit(chart.ChartPath, new Core.ScoreRecord
            {
                Score = 950000, Accuracy = 0.96, MaxCombo = 400,
            });

            var best = Core.ScoreStore.Best(chart.ChartPath);
            GD.Print($"[check] best={best?.Score} acc={best?.Accuracy:0.00}");

            Game.Instance?.ShowSongSelect();
            await Frames(8);
            Capture(outDir, "select_best");
        }

        GetTree().Quit();
    }

    private async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void Capture(string dir, string name)
    {
        var img = GetViewport().GetTexture()?.GetImage();
        img?.SavePng(Path.Combine(dir, name + ".png"));
        GD.Print($"[check] saved {name}");
    }
}
