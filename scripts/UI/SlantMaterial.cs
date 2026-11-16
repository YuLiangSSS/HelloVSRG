using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 斜轨用的 CanvasItem 材质：在顶点阶段把坐标按高度横向错切，
/// 让整个游玩区域（轨道、音符、判定线）呈现伪 3D 的斜轨效果。
/// u_slant 为斜率（x += slant * (y - pivot_y)）。
/// </summary>
public static class SlantMaterial
{
    private const string ShaderCode = @"
shader_type canvas_item;

uniform float u_slant = 0.0;
uniform float u_pivot_y = 0.0;

void vertex() {
    VERTEX.x += u_slant * (VERTEX.y - u_pivot_y);
}
";

    public static ShaderMaterial Create()
        => new() { Shader = new Shader { Code = ShaderCode } };
}
