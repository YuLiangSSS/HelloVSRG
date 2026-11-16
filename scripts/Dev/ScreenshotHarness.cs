using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

namespace HelloVSRG.Dev;

/// <summary>
/// 开发期截图辅助：加载主场景，按指令切换页面，等待若干帧后用 viewport 抓图。
/// 用法（环境变量）：
///   SHOT_OUT   输出目录（默认临时目录）
///   SHOT_STEPS 逗号分隔的步骤名，如 "menu,select,settings"
/// 每个步骤会截一张 "SHOT_OUT/<step>.png"。
/// </summary>
public sealed partial class ScreenshotHarness : Node
{
    private static readonly string[] DefaultSteps =
    {
        "menu", "select", "library", "guide", "settings", "judge", "colors", "skineditor", "hudeditor", "preview"
    };

    public override async void _Ready()
    {
        string outDir = OS.GetEnvironment("SHOT_OUT");
        if (string.IsNullOrEmpty(outDir))
            outDir = Path.Combine(Path.GetTempPath(), "hvsrg_shots");
        Directory.CreateDirectory(outDir);

        string stepsEnv = OS.GetEnvironment("SHOT_STEPS");
        string[] steps = string.IsNullOrEmpty(stepsEnv)
            ? DefaultSteps
            : stepsEnv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var main = GD.Load<PackedScene>("res://scenes/Main.tscn").Instantiate();
        AddChild(main);

        // 等主场景把 UI 建出来
        await WaitFrames(4);

        foreach (var step in steps)
        {
            switch (step)
            {
                case "menu": break;
                case "select": Game.Instance?.ShowSongSelect(); break;
                case "library": Game.Instance?.ShowLibrary(); break;
                case "guide": Game.Instance?.ShowGuide(); break;
                case "stats": Game.Instance?.ShowStats(); break;
                case "settings": Game.Instance?.ShowSettings(); break;
                case "judge": Game.Instance?.ShowJudgeEditor(null); break;
                case "colors": Game.Instance?.ShowColorEditor(null); break;
                case "skineditor": Game.Instance?.ShowSkinEditor(null); break;
                case "hudeditor": Game.Instance?.ShowHudEditor(null); break;
                case "preview":
                {
                    var songs = Core.ChartLibrary.Scan();
                    if (songs.Count > 0 && songs[0].Charts.Count > 0)
                        Game.Instance?.ShowChartPreview(songs[0].Charts[0]);
                    break;
                }
                case "play":
                {
                    var songs = Core.ChartLibrary.Scan();
                    if (songs.Count > 0 && songs[0].Charts.Count > 0)
                        Game.Instance?.StartPlay(songs[0].Charts[0]);
                    break;
                }
                case "autoplay":
                {
                    var songs = Core.ChartLibrary.Scan();
                    if (songs.Count > 0 && songs[0].Charts.Count > 0)
                        Game.Instance?.StartAutoplay(songs[0].Charts[0], 40000);
                    break;
                }
                case "result":
                {
                    // 用自动回放跳到接近结尾，等它自然结算，抓结算面板
                    var songs = Core.ChartLibrary.Scan();
                    if (songs.Count > 0 && songs[0].Charts.Count > 0)
                    {
                        var chart = songs[0].Charts[0];
                        double end = 0;
                        foreach (var n in chart.Notes) end = Math.Max(end, n.EndTime);
                        Game.Instance?.StartAutoplay(chart, Math.Max(0, end - 500));
                    }
                    break;
                }
                default: continue;
            }

            await WaitFrames(step switch
            {
                "play" or "autoplay" => 150,
                "result" => 400,
                _ => 6,
            });
            Capture(outDir, step);
            GD.Print($"[shot] {step} -> {Path.Combine(outDir, step + ".png")}");
        }

        GetTree().Quit();
    }

    private async Task WaitFrames(int count)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void Capture(string dir, string name)
    {
        var tex = GetViewport().GetTexture();
        if (tex == null) return;
        var img = tex.GetImage();
        if (img == null) return;
        img.SavePng(Path.Combine(dir, name + ".png"));
    }
}
