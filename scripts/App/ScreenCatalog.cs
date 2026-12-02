using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Screens;

namespace HelloVSRG.App;

/// <summary>
/// 界面注册表。导航历史只保存 Page 类型，返回时由这里统一重建页面。
/// 新增页面只需要注册一次，Game 不再维护一串 if/else。
/// </summary>
public static class ScreenCatalog
{
    private static readonly Dictionary<Type, Func<Screen>> Factories = new()
    {
        [typeof(MainMenuScreen)] = static () => new MainMenuScreen(),
        [typeof(SongSelectScreen)] = static () => new SongSelectScreen(),
        [typeof(LibraryScreen)] = static () => new LibraryScreen(),
        [typeof(GuideScreen)] = static () => new GuideScreen(),
        [typeof(StatsScreen)] = static () => new StatsScreen(),
        [typeof(KeyStatsScreen)] = static () => new KeyStatsScreen(),
        [typeof(SettingsScreen)] = static () => new SettingsScreen(),
        [typeof(SkinEditorScreen)] = static () => new SkinEditorScreen(),
        [typeof(HudEditorScreen)] = static () => new HudEditorScreen(),
        [typeof(JudgeEditorScreen)] = static () => new JudgeEditorScreen(),
        [typeof(ColorEditorScreen)] = static () => new ColorEditorScreen(),
        [typeof(CalibrationScreen)] = static () => new CalibrationScreen(),
        [typeof(ChartAnalysisScreen)] = static () => new ChartAnalysisScreen(),
        [typeof(ListeningScreen)] = static () => new ListeningScreen(),
    };

    /// <summary>创建可重建的无参页面；未注册返回 null。</summary>
    public static Screen? Create(Type type)
    {
        if (!Factories.TryGetValue(type, out var factory)) return null;
        try
        {
            return factory();
        }
        catch (Exception e)
        {
            GD.PushError($"无法创建界面 {type.Name}: {e.Message}");
            return null;
        }
    }

    public static bool IsRegistered(Type type) => Factories.ContainsKey(type);
}
