using Assimp;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using SharpGLTF.Schema2;
using StbImageSharp;

namespace AutoChessGame.Engine;

/// <summary>
/// Forward renderer: OpenGL context, shaders, meshes, directional light.
/// Draws static meshes with Phong-style lighting. Supports placeholder cube and Assimp-loaded models (e.g. GLB).
/// GLB models support vertex colors, TEXCOORD_0, and base color texture (UV / texture painting from Blender).
/// </summary>
public class Renderer
{
    private int _shaderProgram;
    private int _cubeVao;
    private int _cubeVertexCount;
    private int _defaultWhiteTexture;
    private readonly Dictionary<string, (int Vao, int IndexCount, int TextureId)> _loadedMeshes = new();
    private bool _initialized;
    private Vector3 _lightDir = Vector3.Normalize(new Vector3(0.5f, -1f, 0.3f));
    private Vector3 _lightColor = new Vector3(1f, 1f, 1f);

    /// <summary>Directional light direction (world space).</summary>
    public Vector3 LightDirection { get => _lightDir; set => _lightDir = Vector3.Normalize(value); }

    /// <summary>Directional light color.</summary>
    public Vector3 LightColor { get => _lightColor; set => _lightColor = value; }

    /// <summary>
    /// Initialize OpenGL state, load shaders, create placeholder cube mesh.
    /// Call once after the GL context is current (e.g. in OnLoad).
    /// </summary>
    /// <param name="shaderDir">Directory containing basic.vert and basic.frag (e.g. AppContext.BaseDirectory + "Shaders").</param>
    public void Initialize(string? shaderDir = null)
    {
        if (_initialized) return;
        shaderDir ??= Path.Combine(AppContext.BaseDirectory, "Shaders");

        GL.Enable(EnableCap.DepthTest);
        GL.Enable(EnableCap.CullFace);
        GL.CullFace(TriangleFace.Back);
        GL.ClearColor(0.1f, 0.15f, 0.2f, 1f);

        _shaderProgram = CreateShaderProgram(
            Path.Combine(shaderDir, "basic.vert"),
            Path.Combine(shaderDir, "basic.frag"));

        CreatePlaceholderCube(out _cubeVao, out _cubeVertexCount);
        _defaultWhiteTexture = CreateDefaultWhiteTexture();
        _initialized = true;
    }

    /// <summary>Create a 1x1 white texture for meshes without a base color texture.</summary>
    private static int CreateDefaultWhiteTexture()
    {
        int tex = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, tex);
        const byte white = 255;
        var pixels = new byte[] { white, white, white, white };
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, 1, 1, 0,
            OpenTK.Graphics.OpenGL4.PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.BindTexture(TextureTarget.Texture2D, 0);
        return tex;
    }

    /// <summary>Clear back buffer and depth. Call at start of each frame.</summary>
    public void Clear()
    {
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
    }

    /// <summary>Draw the scene using the current view and projection matrices.</summary>
    public void DrawScene(Scene scene, Matrix4 view, Matrix4 projection)
    {
        GL.UseProgram(_shaderProgram);
        SetUniforms(view, projection);

        foreach (var obj in scene.Objects)
        {
            if (obj.MeshId == "placeholder" || obj.MeshId == "cube")
            {
                SetModelMatrix(obj.WorldMatrix);
                SetObjectColor(obj.Color ?? new Vector3(0.8f, 0.6f, 0.4f));
                GL.ActiveTexture(TextureUnit.Texture0);
                GL.BindTexture(TextureTarget.Texture2D, _defaultWhiteTexture);
                // Bind cube VAO first so we don't corrupt the previously bound mesh VAO when disabling attribs
                GL.BindVertexArray(_cubeVao);
                GL.DisableVertexAttribArray(2);
                GL.VertexAttrib3(2, 1f, 1f, 1f);
                GL.DisableVertexAttribArray(3);
                GL.VertexAttrib2(3, 0f, 0f);
                GL.DrawElements(OpenTK.Graphics.OpenGL4.PrimitiveType.Triangles, _cubeVertexCount, DrawElementsType.UnsignedInt, 0);
                continue;
            }
            var (vao, indexCount, textureId) = GetOrLoadMesh(obj.MeshId);
            // Same transform as cube: only WorldMatrix (Position, RotationY, Scale). No extra rotation or offset.
            SetModelMatrix(obj.WorldMatrix);
            if (indexCount > 0)
            {
                SetObjectColor(obj.Color ?? new Vector3(0.9f, 0.5f, 0.2f));
                int texToBind = textureId != 0 ? textureId : _defaultWhiteTexture;
                GL.ActiveTexture(TextureUnit.Texture0);
                GL.BindTexture(TextureTarget.Texture2D, texToBind);
                GL.BindVertexArray(vao);
                GL.DrawElements(OpenTK.Graphics.OpenGL4.PrimitiveType.Triangles, indexCount, DrawElementsType.UnsignedInt, 0);
                // Debug: draw a cube at the SAME transform. Set AUTOCHESS_DEBUG_CUBE_UNITS=1 when running.
                // If the cube is on the bench/tile but the mesh is elsewhere → mesh origin/scale is wrong.
                // If the cube is also in the wrong place → transform/code is wrong.
                if (Environment.GetEnvironmentVariable("AUTOCHESS_DEBUG_CUBE_UNITS") == "1")
                {
                    GL.BindVertexArray(_cubeVao);
                    GL.DisableVertexAttribArray(2);
                    GL.VertexAttrib3(2, 0.2f, 0.8f, 1f); // bright cyan so it stands out
                    GL.DisableVertexAttribArray(3);
                    GL.VertexAttrib2(3, 0f, 0f);
                    GL.DrawElements(OpenTK.Graphics.OpenGL4.PrimitiveType.Triangles, _cubeVertexCount, DrawElementsType.UnsignedInt, 0);
                }
            }
            else
            {
                SetObjectColor(obj.Color ?? new Vector3(0.9f, 0.5f, 0.2f));
                GL.ActiveTexture(TextureUnit.Texture0);
                GL.BindTexture(TextureTarget.Texture2D, _defaultWhiteTexture);
                GL.BindVertexArray(_cubeVao);
                GL.DisableVertexAttribArray(2);
                GL.VertexAttrib3(2, 1f, 1f, 1f);
                GL.DisableVertexAttribArray(3);
                GL.VertexAttrib2(3, 0f, 0f);
                GL.DrawElements(OpenTK.Graphics.OpenGL4.PrimitiveType.Triangles, _cubeVertexCount, DrawElementsType.UnsignedInt, 0);
            }
        }

        GL.BindVertexArray(0);
        GL.UseProgram(0);
    }

    /// <summary>Set view and projection in shader; light is set once per frame.</summary>
    private void SetUniforms(Matrix4 view, Matrix4 projection)
    {
        int locView = GL.GetUniformLocation(_shaderProgram, "uView");
        int locProj = GL.GetUniformLocation(_shaderProgram, "uProjection");
        int locLightDir = GL.GetUniformLocation(_shaderProgram, "uLightDir");
        int locLightColor = GL.GetUniformLocation(_shaderProgram, "uLightColor");
        int locObjectColor = GL.GetUniformLocation(_shaderProgram, "uObjectColor");
        int locBaseColorTex = GL.GetUniformLocation(_shaderProgram, "uBaseColorTexture");
        GL.UniformMatrix4(locView, false, ref view);
        GL.UniformMatrix4(locProj, false, ref projection);
        GL.Uniform3(locLightDir, _lightDir);
        GL.Uniform3(locLightColor, _lightColor);
        GL.Uniform1(locBaseColorTex, 0); // texture unit 0
        // uObjectColor set per-object in DrawScene
    }

    private void SetObjectColor(Vector3 color)
    {
        int loc = GL.GetUniformLocation(_shaderProgram, "uObjectColor");
        GL.Uniform3(loc, color);
    }

    private void SetModelMatrix(Matrix4 model)
    {
        int loc = GL.GetUniformLocation(_shaderProgram, "uModel");
        GL.UniformMatrix4(loc, false, ref model);
    }

    /// <summary>Resolve modelPath (e.g. "fire_salamander.glb") to full path under Assets/Models.</summary>
    private static string ResolveModelPath(string modelPath)
    {
        if (Path.IsPathRooted(modelPath)) return modelPath;
        return Path.Combine(AppContext.BaseDirectory, "Assets", "Models", modelPath);
    }

    /// <summary>Get cached mesh VAO, index count and texture ID, or load from file. Returns (0, 0, 0) if load fails.</summary>
    private (int Vao, int IndexCount, int TextureId) GetOrLoadMesh(string meshId)
    {
        if (_loadedMeshes.TryGetValue(meshId, out var cached))
            return cached;
        string path = ResolveModelPath(meshId);
        if (!File.Exists(path))
        {
            DebugLogger.Log($"Model file not found: {path}");
            _loadedMeshes[meshId] = (0, 0, 0);
            return (0, 0, 0);
        }
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            var (vao, count, texId) = (ext == ".glb" || ext == ".gltf")
                ? LoadMeshFromGlb(path)
                : LoadMeshFromFile(path);
            _loadedMeshes[meshId] = (vao, count, texId);
            return (vao, count, texId);
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Failed to load mesh '{meshId}': {ex.Message}");
            _loadedMeshes[meshId] = (0, 0, 0);
            return (0, 0, 0);
        }
    }

    /// <summary>Load GLB/GLTF via SharpGLTF. Includes POSITION, NORMAL, COLOR_0, TEXCOORD_0 and base color texture when present.</summary>
    private (int Vao, int IndexCount, int TextureId) LoadMeshFromGlb(string path)
    {
        var model = ModelRoot.Load(path);
        if (model?.LogicalMeshes == null || model.LogicalMeshes.Count == 0)
            return (0, 0, 0);

        var vertices = new List<float>();
        var indices = new List<uint>();
        int vertexOffset = 0;
        Image? baseColorImage = null;

        foreach (var mesh in model.LogicalMeshes)
        {
            foreach (var prim in mesh.Primitives)
            {
                var posAcc = prim.GetVertexAccessor("POSITION");
                if (posAcc == null) continue;
                var posArray = posAcc.AsVector3Array();
                var normAcc = prim.GetVertexAccessor("NORMAL");
                var colorAcc = prim.GetVertexAccessor("COLOR_0");
                var uvAcc = prim.GetVertexAccessor("TEXCOORD_0");
                float matR = 1f, matG = 1f, matB = 1f;
                var baseChannel = prim.Material?.FindChannel("BaseColor");
                if (baseChannel.HasValue)
                {
                    var ch = baseChannel.Value;
#pragma warning disable CS0618
                    var param = ch.Parameter;
#pragma warning restore CS0618
                    matR = param.X; matG = param.Y; matB = param.Z;
                    if (baseColorImage == null && ch.Texture != null)
                        baseColorImage = ch.Texture.PrimaryImage;
                }
                int n = posArray.Count;
                var uvVec2 = uvAcc?.AsVector2Array();
                for (int i = 0; i < n; i++)
                {
                    var v = posArray[i];
                    vertices.Add(v.X); vertices.Add(v.Y); vertices.Add(v.Z);
                    if (normAcc != null && i < normAcc.Count)
                    {
                        var nm = normAcc.AsVector3Array()[i];
                        vertices.Add(nm.X); vertices.Add(nm.Y); vertices.Add(nm.Z);
                    }
                    else
                    {
                        vertices.Add(0); vertices.Add(1); vertices.Add(0);
                    }
                    if (colorAcc != null && i < colorAcc.Count)
                    {
                        var cl = colorAcc.AsVector4Array()[i];
                        vertices.Add(cl.X); vertices.Add(cl.Y); vertices.Add(cl.Z);
                    }
                    else
                    {
                        vertices.Add(matR); vertices.Add(matG); vertices.Add(matB);
                    }
                    if (uvVec2 != null && i < uvVec2.Count)
                    {
                        var uv = uvVec2[i];
                        vertices.Add(uv.X); vertices.Add(uv.Y);
                    }
                    else
                    {
                        vertices.Add(0f); vertices.Add(0f);
                    }
                }
                var triIndices = prim.GetTriangleIndices();
                if (triIndices != null)
                {
                    foreach (var tri in triIndices)
                    {
                        indices.Add((uint)(vertexOffset + tri.A));
                        indices.Add((uint)(vertexOffset + tri.B));
                        indices.Add((uint)(vertexOffset + tri.C));
                    }
                }
                vertexOffset += n;
            }
        }

        if (vertices.Count == 0 || indices.Count == 0)
            return (0, 0, 0);

        int texId = 0;
        if (baseColorImage != null)
            texId = TryCreateTextureFromImage(baseColorImage);

        int vao = GL.GenVertexArray();
        GL.BindVertexArray(vao);
        const int vertexSize = 11 * sizeof(float); // pos(3) + normal(3) + color(3) + uv(2)
        int vbo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        var vertArray = vertices.ToArray();
        GL.BufferData(BufferTarget.ArrayBuffer, vertArray.Length * sizeof(float), vertArray, BufferUsageHint.StaticDraw);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, vertexSize, 0);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, vertexSize, 3 * sizeof(float));
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, vertexSize, 6 * sizeof(float));
        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(3, 2, VertexAttribPointerType.Float, false, vertexSize, 9 * sizeof(float));
        GL.EnableVertexAttribArray(3);
        int ebo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, ebo);
        var idxArray = indices.ToArray();
        GL.BufferData(BufferTarget.ElementArrayBuffer, idxArray.Length * sizeof(uint), idxArray, BufferUsageHint.StaticDraw);
        GL.BindVertexArray(0);
        return (vao, indices.Count, texId);
    }

    /// <summary>Create a GL texture from a SharpGLTF Image (base color). Returns 0 on failure.</summary>
    private static int TryCreateTextureFromImage(Image image)
    {
        byte[]? bytes = null;
        try
        {
            var memImg = image.Content;
            var content = memImg.Content;
            if (content.Length > 0)
                bytes = content.ToArray();
        }
        catch { /* ignore */ }
        if (bytes == null || bytes.Length == 0) return 0;

        try
        {
            using var ms = new MemoryStream(bytes);
            var result = ImageResult.FromStream(ms, ColorComponents.RedGreenBlueAlpha);
            int tex = GL.GenTexture();
            GL.BindTexture(TextureTarget.Texture2D, tex);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, result.Width, result.Height, 0,
                OpenTK.Graphics.OpenGL4.PixelFormat.Rgba, PixelType.UnsignedByte, result.Data);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.BindTexture(TextureTarget.Texture2D, 0);
            return tex;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>Load OBJ/FBX etc. via Assimp; merge all meshes into one VAO (position + normal). No texture; returns TextureId 0.</summary>
    private static (int Vao, int IndexCount, int TextureId) LoadMeshFromFile(string path)
    {
        using var ctx = new AssimpContext();
        var scene = ctx.ImportFile(path,
            PostProcessSteps.Triangulate |
            PostProcessSteps.GenerateNormals |
            PostProcessSteps.JoinIdenticalVertices);
        if (scene?.Meshes == null || scene.MeshCount == 0)
            return (0, 0, 0);

        var vertices = new List<float>();
        var indices = new List<uint>();
        int vertexOffset = 0;

        foreach (var mesh in scene.Meshes!)
        {
            if (!mesh.HasVertices) continue;
            var verts = mesh.Vertices;
            var norms = mesh.HasNormals ? mesh.Normals : null;
            int n = verts.Count;
            for (int i = 0; i < n; i++)
            {
                var v = verts[i];
                vertices.Add(v.X); vertices.Add(v.Y); vertices.Add(v.Z);
                if (norms != null && i < norms.Count)
                {
                    var nm = norms[i];
                    vertices.Add(nm.X); vertices.Add(nm.Y); vertices.Add(nm.Z);
                }
                else
                {
                    vertices.Add(0); vertices.Add(1); vertices.Add(0);
                }
            }
            var meshIndices = mesh.GetUnsignedIndices();
            if (meshIndices != null)
            {
                foreach (uint idx in meshIndices)
                    indices.Add((uint)(vertexOffset + idx));
            }
            vertexOffset += n;
        }

        if (vertices.Count == 0 || indices.Count == 0)
            return (0, 0, 0);

        int vao = GL.GenVertexArray();
        GL.BindVertexArray(vao);
        const int vertexSize = 6 * sizeof(float);
        int vbo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        var vertArray = vertices.ToArray();
        GL.BufferData(BufferTarget.ArrayBuffer, vertArray.Length * sizeof(float), vertArray, BufferUsageHint.StaticDraw);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, vertexSize, 0);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, vertexSize, 3 * sizeof(float));
        GL.EnableVertexAttribArray(1);
        int ebo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, ebo);
        var idxArray = indices.ToArray();
        GL.BufferData(BufferTarget.ElementArrayBuffer, idxArray.Length * sizeof(uint), idxArray, BufferUsageHint.StaticDraw);
        GL.BindVertexArray(0);
        return (vao, indices.Count, 0);
    }

    private static int CreateShaderProgram(string vertPath, string fragPath)
    {
        string vertSrc = File.Exists(vertPath) ? File.ReadAllText(vertPath) : throw new FileNotFoundException("Vertex shader not found", vertPath);
        string fragSrc = File.Exists(fragPath) ? File.ReadAllText(fragPath) : throw new FileNotFoundException("Fragment shader not found", fragPath);

        int vs = CompileShader(ShaderType.VertexShader, vertSrc);
        int fs = CompileShader(ShaderType.FragmentShader, fragSrc);
        int program = GL.CreateProgram();
        GL.AttachShader(program, vs);
        GL.AttachShader(program, fs);
        GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int linkOk);
        if (linkOk == 0)
        {
            string log = GL.GetProgramInfoLog(program);
            GL.DeleteProgram(program);
            throw new InvalidOperationException("Shader link failed: " + log);
        }
        GL.DetachShader(program, vs);
        GL.DetachShader(program, fs);
        GL.DeleteShader(vs);
        GL.DeleteShader(fs);
        return program;
    }

    private static int CompileShader(ShaderType type, string source)
    {
        int id = GL.CreateShader(type);
        GL.ShaderSource(id, source);
        GL.CompileShader(id);
        GL.GetShader(id, ShaderParameter.CompileStatus, out int ok);
        if (ok == 0)
        {
            string log = GL.GetShaderInfoLog(id);
            GL.DeleteShader(id);
            throw new InvalidOperationException($"Shader compile failed ({type}): " + log);
        }
        return id;
    }

    /// <summary>Create a cube VAO (position + normal) for placeholder rendering.</summary>
    private static void CreatePlaceholderCube(out int vao, out int indexCount)
    {
        float[] positions =
        {
            -0.5f, -0.5f,  0.5f,  0.5f, -0.5f,  0.5f,  0.5f,  0.5f,  0.5f, -0.5f,  0.5f,  0.5f, // front
            -0.5f, -0.5f, -0.5f, -0.5f,  0.5f, -0.5f,  0.5f,  0.5f, -0.5f,  0.5f, -0.5f, -0.5f, // back
            -0.5f,  0.5f, -0.5f, -0.5f,  0.5f,  0.5f,  0.5f,  0.5f,  0.5f,  0.5f,  0.5f, -0.5f, // top
            -0.5f, -0.5f, -0.5f,  0.5f, -0.5f, -0.5f,  0.5f, -0.5f,  0.5f, -0.5f, -0.5f,  0.5f, // bottom
             0.5f, -0.5f, -0.5f,  0.5f,  0.5f, -0.5f,  0.5f,  0.5f,  0.5f,  0.5f, -0.5f,  0.5f, // right
            -0.5f, -0.5f, -0.5f, -0.5f, -0.5f,  0.5f, -0.5f,  0.5f,  0.5f, -0.5f,  0.5f, -0.5f  // left
        };
        float[] normals =
        {
             0,  0,  1,  0,  0,  1,  0,  0,  1,  0,  0,  1,
             0,  0, -1,  0,  0, -1,  0,  0, -1,  0,  0, -1,
             0,  1,  0,  0,  1,  0,  0,  1,  0,  0,  1,  0,
             0, -1,  0,  0, -1,  0,  0, -1,  0,  0, -1,  0,
             1,  0,  0,  1,  0,  0,  1,  0,  0,  1,  0,  0,
            -1,  0,  0, -1,  0,  0, -1,  0,  0, -1,  0,  0
        };
        uint[] indices =
        {
            0, 1, 2, 2, 3, 0, 4, 5, 6, 6, 7, 4, 8, 9, 10, 10, 11, 8,
            12, 13, 14, 14, 15, 12, 16, 17, 18, 18, 19, 16, 20, 21, 22, 22, 23, 20
        };
        indexCount = indices.Length;

        vao = GL.GenVertexArray();
        GL.BindVertexArray(vao);

        int vbo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        int vertexSize = 6 * sizeof(float);
        var interleaved = new float[24 * 6]; // 24 vertices * 6 floats (pos+normal)
        for (int i = 0; i < 24; i++)
        {
            interleaved[i * 6 + 0] = positions[i * 3 + 0];
            interleaved[i * 6 + 1] = positions[i * 3 + 1];
            interleaved[i * 6 + 2] = positions[i * 3 + 2];
            interleaved[i * 6 + 3] = normals[i * 3 + 0];
            interleaved[i * 6 + 4] = normals[i * 3 + 1];
            interleaved[i * 6 + 5] = normals[i * 3 + 2];
        }
        GL.BufferData(BufferTarget.ArrayBuffer, interleaved.Length * sizeof(float), interleaved, BufferUsageHint.StaticDraw);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, vertexSize, 0);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, vertexSize, 3 * sizeof(float));
        GL.EnableVertexAttribArray(1);

        int ebo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, ebo);
        GL.BufferData(BufferTarget.ElementArrayBuffer, indices.Length * sizeof(uint), indices, BufferUsageHint.StaticDraw);

        GL.BindVertexArray(0);
    }
}
