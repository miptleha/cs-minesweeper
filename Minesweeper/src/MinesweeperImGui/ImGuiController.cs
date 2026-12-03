using System.Numerics;
using ImGuiNET;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

/// <summary>
/// Мост между Silk.NET (окно, GL, ввод) и ImGui.NET: переносит ввод,
/// создаёт шрифтовой атлас и устройства ImGui, рендерит draw-data через OpenGL.
/// Идиоматичный контроллер из туториалов Silk.NET + ImGui.NET.
/// </summary>
public sealed class ImGuiController : IDisposable
{
    private readonly GL _gl;
    private readonly IView _view;
    private uint _fontTexture;
    private uint _shaderHandle;
    private uint _vaoHandle;
    private int _attribLocationTex;
    private int _attribLocationProjMtx;
    private int _attribLocationVtxPos;
    private int _attribLocationVtxUV;
    private int _attribLocationVtxColor;
    private uint _vboHandle;
    private uint _elementsHandle;

    private bool _frameBegun;

    public ImGuiController(GL gl, IView view)
    {
        _gl = gl;
        _view = view;
        ImGui.CreateContext();
        var io = ImGui.GetIO();

        // Кириллица: свой шрифт из ttf с glyph-диапазоном. Добавляем ПЕРВЫМ,
        // чтобы он стал основным шрифтом (Fonts[0]).
        // При отсутствии файлов остаётся дефолтный шрифт (латиница).
        TryAddCyrillicFont(io);
        if (io.Fonts.Fonts.Size == 0)
            io.Fonts.AddFontDefault();

        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;
        CreateDeviceResources();
        SetPerFrameImGuiData(1f / 60f);
        ImGui.NewFrame();
        _frameBegun = true;
    }

    private static unsafe void TryAddCyrillicFont(ImGuiIOPtr io)
    {
        string[] candidates =
        {
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
            "C:\\Windows\\Fonts\\segoeui.ttf",
            "C:\\Windows\\Fonts\\arial.ttf",
        };
        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                io.Fonts.AddFontFromFileTTF(path, 16, null, io.Fonts.GetGlyphRangesCyrillic());
                return;
            }
        }
    }

    public void WindowResized(int width, int height) => _gl.Viewport(0, 0, (uint)width, (uint)height);

    /// <summary>Загружает PNG-байты в GL-текстуру. Вызывается один раз на ассет (кэш в TextureCache).</summary>
    public unsafe nint CreateTextureFromBytes(byte[] rgba, int width, int height)
    {
        uint handle = _gl.GenTexture();
        _gl.BindTexture(GLEnum.Texture2D, handle);
        fixed (void* ptr = rgba)
        {
            _gl.TexImage2D(GLEnum.Texture2D, 0, (int)GLEnum.Rgba, (uint)width, (uint)height, 0, GLEnum.Rgba, GLEnum.UnsignedByte, ptr);
        }
        _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Linear);
        _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Linear);
        _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)GLEnum.ClampToEdge);
        _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)GLEnum.ClampToEdge);
        return (nint)handle;
    }

    public void Update(float deltaSeconds)
    {
        if (_frameBegun)
            ImGui.Render();
        SetPerFrameImGuiData(deltaSeconds);
        UpdateInput();
        _frameBegun = true;
        ImGui.NewFrame();
    }

    public void Render()
    {
        if (!_frameBegun)
            return;
        _frameBegun = false;
        ImGui.Render();
        RenderImDrawData(ImGui.GetDrawData());
    }

    private void UpdateInput()
    {
        var io = ImGui.GetIO();
        var mouse = MouseState;
        io.AddMousePosEvent(mouse.X, mouse.Y);
        io.AddMouseButtonEvent(0, mouse.IsLeftDown);
        io.AddMouseButtonEvent(1, mouse.IsRightDown);
        io.AddMouseButtonEvent(2, mouse.IsMiddleDown);
    }

    private void SetPerFrameImGuiData(float deltaSeconds)
    {
        var io = ImGui.GetIO();
        io.DisplaySize = new Vector2(_view.FramebufferSize.X, _view.FramebufferSize.Y);
        io.DisplayFramebufferScale = Vector2.One;
        io.DeltaTime = deltaSeconds;
    }

    // MouseState проксируется из Program через статическое поле.
    public static (float X, float Y, bool IsLeftDown, bool IsRightDown, bool IsMiddleDown) MouseState { get; set; }
    public static List<(char C, bool Down)> CharEvents { get; } = new();
    public static Dictionary<ImGuiKey, bool> KeyStates { get; } = new();

    private void CreateDeviceResources() { CreateFontTexture(); SetupBackend(); }

    private unsafe void SetupBackend()
    {
        _shaderHandle = _gl.CreateProgram();
        var vertexShader = _gl.CreateShader(GLEnum.VertexShader);
        _gl.ShaderSource(vertexShader, VertexSource);
        _gl.CompileShader(vertexShader);
        var fragmentShader = _gl.CreateShader(GLEnum.FragmentShader);
        _gl.ShaderSource(fragmentShader, FragmentSource);
        _gl.CompileShader(fragmentShader);
        _gl.AttachShader(_shaderHandle, vertexShader);
        _gl.AttachShader(_shaderHandle, fragmentShader);
        _gl.LinkProgram(_shaderHandle);

        _attribLocationTex = _gl.GetUniformLocation(_shaderHandle, "Texture"u8);
        _attribLocationProjMtx = _gl.GetUniformLocation(_shaderHandle, "ProjMtx"u8);
        _attribLocationVtxPos = _gl.GetAttribLocation(_shaderHandle, "Position"u8);
        _attribLocationVtxUV = _gl.GetAttribLocation(_shaderHandle, "UV"u8);
        _attribLocationVtxColor = _gl.GetAttribLocation(_shaderHandle, "Color"u8);

        _vboHandle = _gl.GenBuffer();
        _elementsHandle = _gl.GenBuffer();
        _vaoHandle = _gl.GenVertexArray();

        RecreateFontDeviceTexture();
    }

    private unsafe void RecreateFontDeviceTexture()
    {
        var io = ImGui.GetIO();
        io.Fonts.GetTexDataAsRGBA32(out byte* pixels, out var width, out var height, out _);
        _fontTexture = (uint)CreateTextureFromBytes(new ReadOnlySpan<byte>(pixels, width * height * 4).ToArray(), width, height);
        io.Fonts.SetTexID((nint)_fontTexture);
        io.Fonts.ClearTexData();
    }

    private unsafe void CreateFontTexture() { }

    public unsafe void RenderImDrawData(ImDrawDataPtr drawData)
    {
        if (drawData.CmdListsCount == 0) return;

        // Viewport должен совпадать с текущим фреймбуфером каждый кадр
        // (иначе после ресайза окна изображение растягивается).
        _gl.Viewport(0, 0, (uint)_view.FramebufferSize.X, (uint)_view.FramebufferSize.Y);
        _gl.Enable(GLEnum.Blend);
        _gl.BlendEquation(GLEnum.FuncAdd);
        _gl.BlendFuncSeparate(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha, GLEnum.One, GLEnum.OneMinusSrcAlpha);
        _gl.Disable(GLEnum.CullFace);
        _gl.Disable(GLEnum.DepthTest);
        _gl.Enable(GLEnum.ScissorTest);

        _gl.UseProgram(_shaderHandle);
        _gl.Uniform1(_attribLocationTex, 0);
        var ortho = Matrix4x4.CreateOrthographicOffCenter(0f, _view.FramebufferSize.X, _view.FramebufferSize.Y, 0f, -1f, 1f);
        _gl.UniformMatrix4(_attribLocationProjMtx, 1, false, (float*)&ortho);

        _gl.BindVertexArray(_vaoHandle);
        _gl.BindBuffer(GLEnum.ArrayBuffer, _vboHandle);
        _gl.BindBuffer(GLEnum.ElementArrayBuffer, _elementsHandle);

        var vertexSize = sizeof(ImDrawVert);
        _gl.EnableVertexAttribArray((uint)_attribLocationVtxPos);
        _gl.EnableVertexAttribArray((uint)_attribLocationVtxUV);
        _gl.EnableVertexAttribArray((uint)_attribLocationVtxColor);
        _gl.VertexAttribPointer((uint)_attribLocationVtxPos, 2, GLEnum.Float, false, (uint)vertexSize, (void*)0);
        _gl.VertexAttribPointer((uint)_attribLocationVtxUV, 2, GLEnum.Float, false, (uint)vertexSize, (void*)8);
        _gl.VertexAttribPointer((uint)_attribLocationVtxColor, 4, GLEnum.UnsignedByte, true, (uint)vertexSize, (void*)16);

        drawData.ScaleClipRects(ImGui.GetIO().DisplayFramebufferScale);

        for (var n = 0; n < drawData.CmdListsCount; n++)
        {
            var cmdList = drawData.CmdLists[n];

            _gl.BufferData(GLEnum.ArrayBuffer, (nuint)(cmdList.VtxBuffer.Size * vertexSize), (void*)cmdList.VtxBuffer.Data, GLEnum.StreamDraw);
            _gl.BufferData(GLEnum.ElementArrayBuffer, (nuint)(cmdList.IdxBuffer.Size * sizeof(ushort)), (void*)cmdList.IdxBuffer.Data, GLEnum.StreamDraw);

            for (var cmdi = 0; cmdi < cmdList.CmdBuffer.Size; cmdi++)
            {
                var cmd = cmdList.CmdBuffer[cmdi];
                if (cmd.UserCallback != nint.Zero) continue;
                _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Linear);
                _gl.BindTexture(GLEnum.Texture2D, (uint)cmd.TextureId);
                var clip = cmd.ClipRect;
                _gl.Scissor((int)clip.X, (int)(_view.FramebufferSize.Y - clip.W), (uint)(clip.Z - clip.X), (uint)(clip.W - clip.Y));
                _gl.DrawElements(GLEnum.Triangles, cmd.ElemCount, GLEnum.UnsignedShort, (void*)(cmd.IdxOffset * sizeof(ushort)));
            }
        }

        _gl.Disable(GLEnum.Blend);
        _gl.Disable(GLEnum.ScissorTest);
        _gl.BindVertexArray(0);
    }

    private const string VertexSource = @"#version 330 core
layout(location = 0) in vec2 Position;
layout(location = 1) in vec2 UV;
layout(location = 2) in vec4 Color;
uniform mat4 ProjMtx;
out vec2 Frag_UV;
out vec4 Frag_Color;
void main()
{
    Frag_UV = UV;
    Frag_Color = Color;
    gl_Position = ProjMtx * vec4(Position.xy, 0, 1);
}";

    private const string FragmentSource = @"#version 330 core
in vec2 Frag_UV;
in vec4 Frag_Color;
uniform sampler2D Texture;
out vec4 Out_Color;
void main()
{
    Out_Color = Frag_Color * texture(Texture, Frag_UV.st);
}";

    public void Dispose()
    {
        ImGui.DestroyContext();
    }
}
