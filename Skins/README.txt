Skins/
本目录放 osu! 皮肤。每个皮肤一个子文件夹：

Skins/
  SkinName/
    skin.ini        （osu 皮肤配置，mania 段决定各键数的贴图与列宽）
    mania-note1.png
    mania-key1.png
    mania-hit300.png
    ...

也可以直接把 .osk 拖进游戏窗口导入，会自动解包到这里。
本目录已被 .gdignore 排除，Godot 不会导入里面的贴图。

目前读取的 skin.ini 项（只取 mania 部分）：
  [Mania] Keys / ColumnWidth / ColumnSpacing / WidthForNoteHeightScale
          NoteImageN / NH / NL / NT、KeyImageN / ND
          ColourN（列底色）、ColourLightN（按键光）
          Hit0 / Hit50 / Hit100 / Hit200 / Hit300 / Hit300g
贴图命名遵循 osu 约定：mania-note{1|2|S}、mania-key{1|2|S}[D]、mania-hit*，
同时支持 @2x 高清图。皮肤没覆盖到的部分回退到内置纯代码绘制。
