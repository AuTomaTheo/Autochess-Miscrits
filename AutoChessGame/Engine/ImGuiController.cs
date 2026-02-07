using ImGuiNET;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace AutoChessGame.Engine;

/// <summary>
/// Minimal ImGui OpenGL renderer: context, font texture, update IO, render DrawData after 3D scene.
/// Call Create() in OnLoad, Update() before UI code, then your UI (ImGui.Begin/etc), then Render() after 3D.
/// </summary>
public class ImGuiController
{
    private IntPtr _context;
    private int _fontTextureId;
    private int _shaderProgram;
    private int _vbo, _ebo, _vao;
    private int _uniformProjection;
    private bool _frameBegun;

    public void Create()
    {
        _context = ImGui.CreateContext();
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;
        io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;

        CreateFontTexture();
        CreateDeviceObjects();
    }

    public void Destroy()
    {
        ImGui.SetCurrentContext(_context);
        ImGui.DestroyContext(_context);
        GL.DeleteTexture(_fontTextureId);
        GL.DeleteProgram(_shaderProgram);
        GL.DeleteBuffer(_vbo);
        GL.DeleteBuffer(_ebo);
        GL.DeleteVertexArray(_vao);
    }

    /// <summary>Call before your UI code. Sets display size, delta time, and optional mouse/keyboard.
    /// If framebufferWidth/Height differ from width/height (DPI scaling), mouse is scaled so hit-testing matches the rendered UI.</summary>
    public void Update(int width, int height, float deltaSeconds, float mouseX = 0, float mouseY = 0, bool mouseDown0 = false, bool mouseDown1 = false, int? framebufferWidth = null, int? framebufferHeight = null)
    {
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        io.DisplaySize = new System.Numerics.Vector2(width, height);
        int fbW = framebufferWidth ?? width;
        int fbH = framebufferHeight ?? height;
        float scaleX = fbW > 0 ? (float)fbW / width : 1f;
        float scaleY = fbH > 0 ? (float)fbH / height : 1f;
        io.DisplayFramebufferScale = new System.Numerics.Vector2(scaleX, scaleY);
        io.DeltaTime = deltaSeconds > 0 ? deltaSeconds : 0.016f;
        float mx = scaleX != 0 ? mouseX / scaleX : mouseX;
        float my = scaleY != 0 ? mouseY / scaleY : mouseY;
        io.MousePos = new System.Numerics.Vector2(mx, my);
        io.MouseDown[0] = mouseDown0;
        io.MouseDown[1] = mouseDown1;
        ImGui.NewFrame();
        _frameBegun = true;
    }

    /// <summary>Call after your UI code and after 3D scene. Renders ImGui draw data.</summary>
    public void Render()
    {
        if (!_frameBegun) return;
        ImGui.SetCurrentContext(_context);
        _frameBegun = false;
        ImGui.Render();
        RenderDrawData(ImGui.GetDrawData());
    }

    private void CreateFontTexture()
    {
        var io = ImGui.GetIO();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr pixels, out int width, out int height);
        _fontTextureId = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, _fontTextureId);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, width, height, 0, OpenTK.Graphics.OpenGL4.PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        io.Fonts.SetTexID((IntPtr)_fontTextureId);
        GL.BindTexture(TextureTarget.Texture2D, 0);
    }

    private void CreateDeviceObjects()
    {
        string vert = @"#version 330 core
layout (location = 0) in vec2 Position;
layout (location = 1) in vec2 UV;
layout (location = 2) in vec4 Color;
uniform mat4 ProjMtx;
out vec2 Frag_UV;
out vec4 Frag_Color;
void main() {
    Frag_UV = UV;
    Frag_Color = Color;
    gl_Position = ProjMtx * vec4(Position, 0, 1);
}";
        string frag = @"#version 330 core
in vec2 Frag_UV;
in vec4 Frag_Color;
uniform sampler2D Texture;
out vec4 Out_Color;
void main() {
    Out_Color = Frag_Color * texture(Texture, Frag_UV);
}";
        int vs = GL.CreateShader(ShaderType.VertexShader);
        GL.ShaderSource(vs, vert);
        GL.CompileShader(vs);
        int fs = GL.CreateShader(ShaderType.FragmentShader);
        GL.ShaderSource(fs, frag);
        GL.CompileShader(fs);
        _shaderProgram = GL.CreateProgram();
        GL.AttachShader(_shaderProgram, vs);
        GL.AttachShader(_shaderProgram, fs);
        GL.LinkProgram(_shaderProgram);
        GL.DeleteShader(vs);
        GL.DeleteShader(fs);
        _uniformProjection = GL.GetUniformLocation(_shaderProgram, "ProjMtx");

        _vao = GL.GenVertexArray();
        _vbo = GL.GenBuffer();
        _ebo = GL.GenBuffer();
        GL.BindVertexArray(_vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 20, 0);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, 20, 8);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(2, 4, VertexAttribPointerType.UnsignedByte, true, 20, 16);
        GL.EnableVertexAttribArray(2);
        GL.BindVertexArray(0);
    }

    private void RenderDrawData(ImDrawDataPtr data)
    {
        if (data.CmdListsCount == 0) return;
        int w = (int)(data.DisplaySize.X * data.FramebufferScale.X);
        int h = (int)(data.DisplaySize.Y * data.FramebufferScale.Y);
        if (w <= 0 || h <= 0) return;

        GL.Enable(EnableCap.Blend);
        GL.BlendEquation(BlendEquationMode.FuncAdd);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        GL.Disable(EnableCap.CullFace);
        GL.Disable(EnableCap.DepthTest);

        Matrix4 ortho = Matrix4.CreateOrthographicOffCenter(0, data.DisplaySize.X, data.DisplaySize.Y, 0, -1, 1);
        GL.UseProgram(_shaderProgram);
        GL.UniformMatrix4(_uniformProjection, false, ref ortho);
        GL.BindVertexArray(_vao);

        for (int n = 0; n < data.CmdListsCount; n++)
        {
            ImDrawListPtr list = data.CmdLists[n];
            GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            GL.BufferData(BufferTarget.ArrayBuffer, list.VtxBuffer.Size * 20, list.VtxBuffer.Data, BufferUsageHint.StreamDraw);
            GL.BindBuffer(BufferTarget.ElementArrayBuffer, _ebo);
            GL.BufferData(BufferTarget.ElementArrayBuffer, list.IdxBuffer.Size * 2, list.IdxBuffer.Data, BufferUsageHint.StreamDraw);

            for (int i = 0; i < list.CmdBuffer.Size; i++)
            {
                ImDrawCmdPtr cmd = list.CmdBuffer[i];
                if (cmd.UserCallback != IntPtr.Zero) continue;
                GL.BindTexture(TextureTarget.Texture2D, (int)cmd.TextureId);
                GL.Scissor((int)cmd.ClipRect.X, (int)(h - cmd.ClipRect.W), (int)(cmd.ClipRect.Z - cmd.ClipRect.X), (int)(cmd.ClipRect.W - cmd.ClipRect.Y));
                GL.DrawElements(PrimitiveType.Triangles, (int)cmd.ElemCount, DrawElementsType.UnsignedShort, (IntPtr)(cmd.IdxOffset * 2));
            }
        }

        GL.BindVertexArray(0);
        GL.UseProgram(0);
        GL.Disable(EnableCap.Blend);
        GL.Enable(EnableCap.DepthTest);
    }
}
