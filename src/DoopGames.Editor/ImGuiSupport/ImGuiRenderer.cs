using System.Runtime.InteropServices;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Num = System.Numerics;

namespace DoopGames.Editor.ImGuiSupport;

/// <summary>Feeds MonoGame input into Dear ImGui and draws ImGui's output with MonoGame.</summary>
public sealed unsafe class ImGuiRenderer : IDisposable
{
    private readonly Game _game;
    private readonly GraphicsDevice _gd;
    private readonly BasicEffect _effect;
    private readonly RasterizerState _rasterizer;
    private readonly Dictionary<IntPtr, Texture2D> _textures = new();
    private readonly Dictionary<Texture2D, IntPtr> _textureIds = new();
    private int _nextTextureId = 1;
    private IntPtr? _fontTextureId;

    private byte[] _vertexData = Array.Empty<byte>();
    private VertexBuffer? _vertexBuffer;
    private int _vertexBufferSize;
    private byte[] _indexData = Array.Empty<byte>();
    private IndexBuffer? _indexBuffer;
    private int _indexBufferSize;

    private int _scrollWheel;
    private int _scrollWheelH;
    private readonly Keys[] _allKeys = Enum.GetValues<Keys>();

    private static readonly VertexDeclaration VertexDecl = new(
        sizeof(ImDrawVert),
        new VertexElement(0, VertexElementFormat.Vector2, VertexElementUsage.Position, 0),
        new VertexElement(8, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
        new VertexElement(16, VertexElementFormat.Color, VertexElementUsage.Color, 0));

    public ImGuiRenderer(Game game)
    {
        _game = game;
        _gd = game.GraphicsDevice;
        ImGui.SetCurrentContext(ImGui.CreateContext());
        _effect = new BasicEffect(_gd) { TextureEnabled = true, VertexColorEnabled = true };
        _rasterizer = new RasterizerState
        {
            CullMode = CullMode.None,
            DepthBias = 0,
            FillMode = FillMode.Solid,
            MultiSampleAntiAlias = false,
            ScissorTestEnable = true,
            SlopeScaleDepthBias = 0,
        };
        game.Window.TextInput += (_, e) =>
        {
            if (e.Character == '\t') return;
            ImGui.GetIO().AddInputCharacter(e.Character);
        };
    }

    /// <summary>Uploads the font atlas. Call after adding fonts to <c>ImGui.GetIO().Fonts</c>.</summary>
    public void RebuildFontAtlas()
    {
        var io = ImGui.GetIO();
        io.Fonts.GetTexDataAsRGBA32(out byte* pixels, out int width, out int height, out int bpp);
        var data = new byte[width * height * bpp];
        Marshal.Copy(new IntPtr(pixels), data, 0, data.Length);
        var tex = new Texture2D(_gd, width, height, false, SurfaceFormat.Color);
        tex.SetData(data);
        if (_fontTextureId.HasValue) UnbindTexture(_fontTextureId.Value);
        _fontTextureId = BindTexture(tex);
        io.Fonts.SetTexID(_fontTextureId.Value);
        io.Fonts.ClearTexData();
    }

    /// <summary>Makes a texture usable in <c>ImGui.Image</c>. Binding the same texture twice returns the same id.</summary>
    public IntPtr BindTexture(Texture2D texture)
    {
        if (_textureIds.TryGetValue(texture, out var existing)) return existing;
        var id = new IntPtr(_nextTextureId++);
        _textures[id] = texture;
        _textureIds[texture] = id;
        return id;
    }

    public void UnbindTexture(IntPtr id)
    {
        if (_textures.Remove(id, out var tex)) _textureIds.Remove(tex);
    }

    public void UnbindTexture(Texture2D texture)
    {
        if (_textureIds.Remove(texture, out var id)) _textures.Remove(id);
    }

    public void BeforeLayout(GameTime gameTime)
    {
        var io = ImGui.GetIO();
        io.DeltaTime = Math.Max((float)gameTime.ElapsedGameTime.TotalSeconds, 1f / 1000f);
        UpdateInput();
        ImGui.NewFrame();
    }

    public void AfterLayout()
    {
        ImGui.Render();
        RenderDrawData(ImGui.GetDrawData());
    }

    private void UpdateInput()
    {
        var io = ImGui.GetIO();
        var pp = _gd.PresentationParameters;
        io.DisplaySize = new Num.Vector2(pp.BackBufferWidth, pp.BackBufferHeight);
        io.DisplayFramebufferScale = Num.Vector2.One;

        if (!_game.IsActive) return;

        var mouse = Mouse.GetState();
        var kb = Keyboard.GetState();
        var pos = DoopGames.Platform.SdlMouse.TryGetPosition(out var p) ? p : new Point(mouse.X, mouse.Y);
        io.AddMousePosEvent(pos.X, pos.Y);
        io.AddMouseButtonEvent(0, mouse.LeftButton == ButtonState.Pressed);
        io.AddMouseButtonEvent(1, mouse.RightButton == ButtonState.Pressed);
        io.AddMouseButtonEvent(2, mouse.MiddleButton == ButtonState.Pressed);
        io.AddMouseWheelEvent((mouse.HorizontalScrollWheelValue - _scrollWheelH) / 120f, (mouse.ScrollWheelValue - _scrollWheel) / 120f);
        _scrollWheel = mouse.ScrollWheelValue;
        _scrollWheelH = mouse.HorizontalScrollWheelValue;

        foreach (var key in _allKeys)
            if (TryMapKey(key, out var imKey))
                io.AddKeyEvent(imKey, kb.IsKeyDown(key));

        io.AddKeyEvent(ImGuiKey.ModCtrl, kb.IsKeyDown(Keys.LeftControl) || kb.IsKeyDown(Keys.RightControl));
        io.AddKeyEvent(ImGuiKey.ModShift, kb.IsKeyDown(Keys.LeftShift) || kb.IsKeyDown(Keys.RightShift));
        io.AddKeyEvent(ImGuiKey.ModAlt, kb.IsKeyDown(Keys.LeftAlt) || kb.IsKeyDown(Keys.RightAlt));
        io.AddKeyEvent(ImGuiKey.ModSuper, kb.IsKeyDown(Keys.LeftWindows) || kb.IsKeyDown(Keys.RightWindows));
    }

    private static bool TryMapKey(Keys key, out ImGuiKey imKey)
    {
        imKey = key switch
        {
            Keys.Back => ImGuiKey.Backspace,
            Keys.Tab => ImGuiKey.Tab,
            Keys.Enter => ImGuiKey.Enter,
            Keys.CapsLock => ImGuiKey.CapsLock,
            Keys.Escape => ImGuiKey.Escape,
            Keys.Space => ImGuiKey.Space,
            Keys.PageUp => ImGuiKey.PageUp,
            Keys.PageDown => ImGuiKey.PageDown,
            Keys.End => ImGuiKey.End,
            Keys.Home => ImGuiKey.Home,
            Keys.Left => ImGuiKey.LeftArrow,
            Keys.Right => ImGuiKey.RightArrow,
            Keys.Up => ImGuiKey.UpArrow,
            Keys.Down => ImGuiKey.DownArrow,
            Keys.Insert => ImGuiKey.Insert,
            Keys.Delete => ImGuiKey.Delete,
            >= Keys.D0 and <= Keys.D9 => ImGuiKey._0 + (key - Keys.D0),
            >= Keys.A and <= Keys.Z => ImGuiKey.A + (key - Keys.A),
            >= Keys.NumPad0 and <= Keys.NumPad9 => ImGuiKey.Keypad0 + (key - Keys.NumPad0),
            Keys.Multiply => ImGuiKey.KeypadMultiply,
            Keys.Add => ImGuiKey.KeypadAdd,
            Keys.Subtract => ImGuiKey.KeypadSubtract,
            Keys.Decimal => ImGuiKey.KeypadDecimal,
            Keys.Divide => ImGuiKey.KeypadDivide,
            >= Keys.F1 and <= Keys.F12 => ImGuiKey.F1 + (key - Keys.F1),
            Keys.LeftShift => ImGuiKey.LeftShift,
            Keys.RightShift => ImGuiKey.RightShift,
            Keys.LeftControl => ImGuiKey.LeftCtrl,
            Keys.RightControl => ImGuiKey.RightCtrl,
            Keys.LeftAlt => ImGuiKey.LeftAlt,
            Keys.RightAlt => ImGuiKey.RightAlt,
            Keys.OemSemicolon => ImGuiKey.Semicolon,
            Keys.OemPlus => ImGuiKey.Equal,
            Keys.OemComma => ImGuiKey.Comma,
            Keys.OemMinus => ImGuiKey.Minus,
            Keys.OemPeriod => ImGuiKey.Period,
            Keys.OemQuestion => ImGuiKey.Slash,
            Keys.OemTilde => ImGuiKey.GraveAccent,
            Keys.OemOpenBrackets => ImGuiKey.LeftBracket,
            Keys.OemCloseBrackets => ImGuiKey.RightBracket,
            Keys.OemPipe => ImGuiKey.Backslash,
            Keys.OemQuotes => ImGuiKey.Apostrophe,
            _ => ImGuiKey.None,
        };
        return imKey != ImGuiKey.None;
    }

    private void RenderDrawData(ImDrawDataPtr drawData)
    {
        if (drawData.CmdListsCount == 0) return;
        var lastViewport = _gd.Viewport;
        var lastScissor = _gd.ScissorRectangle;
        var lastRasterizer = _gd.RasterizerState;
        var lastDepth = _gd.DepthStencilState;
        var lastBlend = _gd.BlendState;

        _gd.BlendFactor = Color.White;
        _gd.BlendState = BlendState.NonPremultiplied;
        _gd.RasterizerState = _rasterizer;
        _gd.DepthStencilState = DepthStencilState.DepthRead;

        drawData.ScaleClipRects(ImGui.GetIO().DisplayFramebufferScale);
        _gd.Viewport = new Viewport(0, 0, _gd.PresentationParameters.BackBufferWidth, _gd.PresentationParameters.BackBufferHeight);

        UpdateBuffers(drawData);
        RenderCommandLists(drawData);

        _gd.Viewport = lastViewport;
        _gd.ScissorRectangle = lastScissor;
        _gd.RasterizerState = lastRasterizer;
        _gd.DepthStencilState = lastDepth;
        _gd.BlendState = lastBlend;
    }

    private void UpdateBuffers(ImDrawDataPtr drawData)
    {
        if (drawData.TotalVtxCount > _vertexBufferSize)
        {
            _vertexBuffer?.Dispose();
            _vertexBufferSize = (int)(drawData.TotalVtxCount * 1.5f);
            _vertexBuffer = new VertexBuffer(_gd, VertexDecl, _vertexBufferSize, BufferUsage.None);
            _vertexData = new byte[_vertexBufferSize * VertexDecl.VertexStride];
        }
        if (drawData.TotalIdxCount > _indexBufferSize)
        {
            _indexBuffer?.Dispose();
            _indexBufferSize = (int)(drawData.TotalIdxCount * 1.5f);
            _indexBuffer = new IndexBuffer(_gd, IndexElementSize.SixteenBits, _indexBufferSize, BufferUsage.None);
            _indexData = new byte[_indexBufferSize * sizeof(ushort)];
        }

        int vtxOffset = 0, idxOffset = 0;
        for (int n = 0; n < drawData.CmdListsCount; n++)
        {
            var cmdList = drawData.CmdLists[n];
            fixed (void* vtxDst = &_vertexData[vtxOffset * VertexDecl.VertexStride])
            fixed (void* idxDst = &_indexData[idxOffset * sizeof(ushort)])
            {
                Buffer.MemoryCopy((void*)cmdList.VtxBuffer.Data, vtxDst, _vertexData.Length - vtxOffset * VertexDecl.VertexStride, cmdList.VtxBuffer.Size * VertexDecl.VertexStride);
                Buffer.MemoryCopy((void*)cmdList.IdxBuffer.Data, idxDst, _indexData.Length - idxOffset * sizeof(ushort), cmdList.IdxBuffer.Size * sizeof(ushort));
            }
            vtxOffset += cmdList.VtxBuffer.Size;
            idxOffset += cmdList.IdxBuffer.Size;
        }
        _vertexBuffer!.SetData(_vertexData, 0, drawData.TotalVtxCount * VertexDecl.VertexStride);
        _indexBuffer!.SetData(_indexData, 0, drawData.TotalIdxCount * sizeof(ushort));
    }

    private void RenderCommandLists(ImDrawDataPtr drawData)
    {
        _gd.SetVertexBuffer(_vertexBuffer);
        _gd.Indices = _indexBuffer;
        var io = ImGui.GetIO();
        _effect.World = Matrix.Identity;
        _effect.View = Matrix.Identity;
        _effect.Projection = Matrix.CreateOrthographicOffCenter(0f, io.DisplaySize.X, io.DisplaySize.Y, 0f, -1f, 1f);

        int vtxOffset = 0, idxOffset = 0;
        for (int n = 0; n < drawData.CmdListsCount; n++)
        {
            var cmdList = drawData.CmdLists[n];
            for (int i = 0; i < cmdList.CmdBuffer.Size; i++)
            {
                var cmd = cmdList.CmdBuffer[i];
                if (cmd.ElemCount == 0) continue;
                if (!_textures.TryGetValue(cmd.TextureId, out var texture)) continue;

                var clip = cmd.ClipRect;
                int x = (int)clip.X, y = (int)clip.Y;
                int w = (int)(clip.Z - clip.X), h = (int)(clip.W - clip.Y);
                if (w <= 0 || h <= 0) continue;
                _gd.ScissorRectangle = new Rectangle(x, y, w, h);
                _effect.Texture = texture;
                foreach (var pass in _effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
#pragma warning disable CS0618 // the vertex-count overload is fine here
                    _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, (int)cmd.VtxOffset + vtxOffset, (int)cmd.IdxOffset + idxOffset, (int)cmd.ElemCount / 3);
#pragma warning restore CS0618
                }
            }
            vtxOffset += cmdList.VtxBuffer.Size;
            idxOffset += cmdList.IdxBuffer.Size;
        }
    }

    public void Dispose()
    {
        _vertexBuffer?.Dispose();
        _indexBuffer?.Dispose();
        _effect.Dispose();
        _rasterizer.Dispose();
    }
}
