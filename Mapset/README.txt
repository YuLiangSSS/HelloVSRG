Mapset/
本目录放歌曲。每个歌曲一个子文件夹，例如：

Mapset/
  Artist - Title/
    audio.mp3        （音频：mp3 / ogg / wav）
    chart.osu        （谱面：一个或多个 osu!mania 难度）
    bg.jpg           （背景图：可选）

也可以直接在游戏里「导入 osz」，会自动在这里生成上述结构。
本目录已被 .gdignore 排除，Godot 不会导入里面的音频与图片。
