using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia.OpenGL;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Rendering;

public sealed record NativeColorGlMetrics(long ShaderCompiles, long SourceUploads, long TextureAllocations,
    long TextureUpdates, long UniformUpdates, long Frames);

/// <summary>Uploads OCIO snapshots and draws them; all color transforms remain authored by OCIO.</summary>
public sealed unsafe class NativeColorGlRenderer : IDisposable
{
    private const int Texture2D = 0x0DE1, Texture3D = 0x806F, Texture0 = 0x84C0, Rgba = 0x1908,
        Rgba8 = 0x8058, Rgba16F = 0x881A, Rgba32F = 0x8814, Float = 0x1406, HalfFloat = 0x140B, UnsignedByte = 0x1401,
        Framebuffer = 0x8D40, ArrayBuffer = 0x8892;
    private readonly GlInterface gl;
    private readonly bool embedded;
    private readonly GetInteger getInteger;
    private readonly GetError getError;
    private readonly UniformInt uniformInt;
    private readonly UniformFloats uniform3, uniformFloats;
    private readonly UniformInts uniformInts;
    private readonly UniformMatrix uniformMatrix;
    private readonly Image3D image3D;
    private readonly SubImage2D subImage2D;
    private readonly SubImage3D subImage3D;
    private readonly ReadPixels readPixels;
    private readonly PixelStore pixelStore;
    private readonly BlendSeparate blendSeparate;
    private readonly Dictionary<string, Texture> textures = new(StringComparer.Ordinal);
    private int sourceTexture, vertexBuffer, vertexArray, program, sourceWidth, sourceHeight, sourceInternalFormat;
    private int histogramTexture, histogramFramebuffer;
    private byte[]? histogramBuffer;
    private const int HistogramWidth = 64, HistogramHeight = 48;
    private string? shaderKey;
    private long shaderCompiles, sourceUploads, allocations, updates, uniforms, frames;
    private bool disposed;
    public int Maximum3DTextureSize { get; }
    public int MaximumTextureSize { get; }
    public int MaximumTextureUnits { get; }
    public string Renderer => gl.Renderer ?? "unknown";
    public NativeColorGlMetrics Metrics => new(shaderCompiles, sourceUploads, allocations, updates, uniforms, frames);

    public NativeColorGlRenderer(GlInterface gl, GlVersion version)
    {
        this.gl = gl; embedded = version.Type == GlProfileType.OpenGLES;
        if (version.Major < 3 || !embedded && version.Major == 3 && version.Minor < 3)
            throw new PlatformNotSupportedException("实时调色需要 OpenGL ES 3.0 或 OpenGL 3.3。");
        getInteger = Proc<GetInteger>("glGetIntegerv"); getError = Proc<GetError>("glGetError");
        uniformInt = Proc<UniformInt>("glUniform1i"); uniform3 = Proc<UniformFloats>("glUniform3fv");
        uniformFloats = Proc<UniformFloats>("glUniform1fv"); uniformInts = Proc<UniformInts>("glUniform1iv");
        uniformMatrix = Proc<UniformMatrix>("glUniformMatrix3fv"); image3D = Proc<Image3D>("glTexImage3D");
        subImage2D = Proc<SubImage2D>("glTexSubImage2D"); subImage3D = Proc<SubImage3D>("glTexSubImage3D");
        readPixels = Proc<ReadPixels>("glReadPixels"); pixelStore = Proc<PixelStore>("glPixelStorei");
        blendSeparate = Proc<BlendSeparate>("glBlendFuncSeparate");
        Maximum3DTextureSize = Integer(0x8073); MaximumTextureSize = Integer(0x0D33); MaximumTextureUnits = Integer(0x8872);
        if (Maximum3DTextureSize < 17 || MaximumTextureUnits < 2) throw new PlatformNotSupportedException("GPU 纹理容量不足。");
        try
        {
            vertexArray = gl.GenVertexArray(); gl.BindVertexArray(vertexArray);
            vertexBuffer = gl.GenBuffer(); gl.BindBuffer(ArrayBuffer, vertexBuffer);
            float[] vertices = [-1, -1, 1, -1, -1, 1, -1, 1, 1, -1, 1, 1];
            fixed (float* pointer = vertices) gl.BufferData(ArrayBuffer, vertices.Length * sizeof(float), (IntPtr)pointer, 0x88E4);
            sourceTexture = gl.GenTexture();
            Check("初始化");
        }
        catch { Dispose(); throw; }
    }

    public static string ShaderForContext(string source, bool openGles)
    {
        if (openGles) return source;
        source = source.Replace("#version 300 es", "#version 330 core", StringComparison.Ordinal);
        source = Regex.Replace(source, @"\bprecision\s+(?:lowp|mediump|highp)\s+\w+\s*;", "");
        return Regex.Replace(source, @"\b(?:lowp|mediump|highp)\b", "");
    }

    public void SetProgram(WMColorGpuProgram snapshot)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (snapshot.PipelineVersion != WMColorPipelineVersion.Current) throw new InvalidOperationException("OCIO 调色管线版本不一致。");
        if (program == 0 || shaderKey != snapshot.ShaderCacheId)
        {
            DeleteProgram();
            var vertex = 0; var fragment = 0;
            try
            {
                vertex = Compile(0x8B31, ShaderForContext("#version 300 es\nin vec2 a_position;out vec2 v_uv;void main(){v_uv=vec2((a_position.x+1.0)*0.5,1.0-(a_position.y+1.0)*0.5);gl_Position=vec4(a_position,0.0,1.0);}", embedded));
                fragment = Compile(0x8B30, ShaderForContext(snapshot.FragmentProgram, embedded));
                program = gl.CreateProgram(); gl.AttachShader(program, vertex); gl.AttachShader(program, fragment);
                var error = gl.LinkProgramAndGetError(program);
                if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException("OCIO Shader 链接失败：" + error);
                shaderKey = snapshot.ShaderCacheId; shaderCompiles++;
            }
            catch { DeleteProgram(); throw; }
            finally { if (vertex != 0) gl.DeleteShader(vertex); if (fragment != 0) gl.DeleteShader(fragment); }
        }
        gl.UseProgram(program); BindGeometry();
        var source = gl.GetUniformLocationString(program, "wm_source");
        if (source < 0) throw new InvalidOperationException("OCIO Shader 缺少源纹理。");
        uniformInt(source, 0);
        var unit = 1;
        foreach (var texture in snapshot.Textures) UploadTexture(texture, unit++);
        foreach (var uniform in snapshot.Uniforms) SetUniform(uniform);
        Check("上传 OCIO 参数");
    }

    public void SetSource(int width, int height, byte[] rgba)
    {
        if (width < 1 || height < 1 || width > MaximumTextureSize || height > MaximumTextureSize || rgba.Length != checked(width * height * 4))
            throw new InvalidOperationException("调色基础图尺寸或像素数据无效。");
        gl.ActiveTexture(Texture0); gl.BindTexture(Texture2D, sourceTexture); Parameters(Texture2D, false);
        pixelStore(0x0CF5, 1); // GL_UNPACK_ALIGNMENT
        fixed (byte* pointer = rgba)
        {
            if (sourceWidth == width && sourceHeight == height && sourceInternalFormat == Rgba8)
                subImage2D(Texture2D, 0, 0, 0, width, height, Rgba, UnsignedByte, (IntPtr)pointer);
            else gl.TexImage2D(Texture2D, 0, Rgba8, width, height, 0, Rgba, UnsignedByte, (IntPtr)pointer);
        }
        sourceWidth = width; sourceHeight = height; sourceInternalFormat = Rgba8; sourceUploads++; Check("上传基础图");
    }

    public void SetSourceHalfFloat(int width, int height, ushort[] rgba16f)
    {
        if (width < 1 || height < 1 || width > MaximumTextureSize || height > MaximumTextureSize || rgba16f.Length != checked(width * height * 4))
            throw new InvalidOperationException("RAW 线性基础图尺寸或像素数据无效。");
        gl.ActiveTexture(Texture0); gl.BindTexture(Texture2D, sourceTexture); Parameters(Texture2D, false);
        pixelStore(0x0CF5, 2); // 2-byte aligned RGBA16F
        fixed (ushort* pointer = rgba16f)
        {
            if (sourceWidth == width && sourceHeight == height && sourceInternalFormat == Rgba16F)
                subImage2D(Texture2D, 0, 0, 0, width, height, Rgba, HalfFloat, (IntPtr)pointer);
            else gl.TexImage2D(Texture2D, 0, Rgba16F, width, height, 0, Rgba, HalfFloat, (IntPtr)pointer);
        }
        sourceWidth = width; sourceHeight = height; sourceInternalFormat = Rgba16F; sourceUploads++; Check("上传 RAW 线性基础图");
    }

    public void Draw(int framebuffer, int width, int height, bool premultiplied = true)
    {
        gl.BindFramebuffer(Framebuffer, framebuffer);
        gl.Disable(0x0B71); gl.Disable(0x0B90); gl.Disable(0x0C11); gl.Disable(0x0B44); gl.Disable(0x0BD0);
        if (!embedded) gl.Disable(0x8DB9); // The OCIO shader already produces sRGB display values.
        gl.Viewport(0, 0, width, height); gl.ClearColor(0, 0, 0, 0); gl.Clear(0x4000);
        if (program == 0 || sourceWidth == 0 || sourceHeight == 0) return;
        var scale = Math.Min(width / (double)sourceWidth, height / (double)sourceHeight);
        var w = Math.Clamp((int)Math.Round(sourceWidth * scale), 1, width); var h = Math.Clamp((int)Math.Round(sourceHeight * scale), 1, height);
        gl.Viewport((width - w) / 2, (height - h) / 2, w, h);
        gl.UseProgram(program); BindGeometry(); gl.ActiveTexture(Texture0); gl.BindTexture(Texture2D, sourceTexture);
        if (premultiplied) { gl.Enable(0x0BE2); blendSeparate(0x0302, 0, 1, 0); } else gl.Disable(0x0BE2);
        gl.DrawArrays(0x0004, 0, 6); frames++; Check("绘制调色预览");
    }

    public void Clear(int framebuffer, int width, int height)
    {
        gl.BindFramebuffer(Framebuffer, framebuffer); gl.Disable(0x0C11); gl.Viewport(0, 0, width, height);
        gl.ClearColor(0, 0, 0, 0); gl.Clear(0x4000);
    }

    public byte[]? SampleHistogramRgba()
    {
        if (disposed || program == 0 || sourceWidth == 0 || sourceHeight == 0) return null;
        var previous = Integer(0x8CA6);
        try
        {
            if (histogramFramebuffer == 0)
            {
                histogramTexture = gl.GenTexture();
                gl.BindTexture(Texture2D, histogramTexture);
                Parameters(Texture2D, false);
                gl.TexImage2D(Texture2D, 0, Rgba8, HistogramWidth, HistogramHeight, 0, Rgba, UnsignedByte, IntPtr.Zero);
                histogramFramebuffer = gl.GenFramebuffer();
                gl.BindFramebuffer(Framebuffer, histogramFramebuffer);
                gl.FramebufferTexture2D(Framebuffer, 0x8CE0, Texture2D, histogramTexture, 0);
                if (gl.CheckFramebufferStatus(Framebuffer) != 0x8CD5)
                {
                    ReleaseHistogramTarget();
                    return null;
                }
                histogramBuffer = new byte[HistogramWidth * HistogramHeight * 4];
            }
            gl.BindFramebuffer(Framebuffer, histogramFramebuffer);
            gl.Disable(0x0B71); gl.Disable(0x0B90); gl.Disable(0x0C11); gl.Disable(0x0B44); gl.Disable(0x0BD0); gl.Disable(0x0BE2);
            if (!embedded) gl.Disable(0x8DB9);
            gl.Viewport(0, 0, HistogramWidth, HistogramHeight);
            gl.UseProgram(program); BindGeometry(); gl.ActiveTexture(Texture0); gl.BindTexture(Texture2D, sourceTexture);
            gl.DrawArrays(0x0004, 0, 6);
            pixelStore(0x0D05, 1);
            fixed (byte* pointer = histogramBuffer!)
                readPixels(0, 0, HistogramWidth, HistogramHeight, Rgba, UnsignedByte, (IntPtr)pointer);
            if (getError() != 0) return null;
            return histogramBuffer;
        }
        finally
        {
            gl.BindFramebuffer(Framebuffer, previous);
        }
    }

    private void ReleaseHistogramTarget()
    {
        if (histogramFramebuffer != 0) gl.DeleteFramebuffer(histogramFramebuffer);
        if (histogramTexture != 0) gl.DeleteTexture(histogramTexture);
        histogramFramebuffer = histogramTexture = 0;
        histogramBuffer = null;
    }

    public byte[] Validate(WMColorPreviewValidationRequest request)
    {
        var previous = Integer(0x8CA6); var target = 0; var framebuffer = 0;
        try
        {
            SetProgram(request.Program); SetSource(request.Width, request.Height, request.SourceRgba);
            target = gl.GenTexture(); gl.BindTexture(Texture2D, target); Parameters(Texture2D, true);
            gl.TexImage2D(Texture2D, 0, Rgba8, request.Width, request.Height, 0, Rgba, UnsignedByte, IntPtr.Zero);
            framebuffer = gl.GenFramebuffer(); gl.BindFramebuffer(Framebuffer, framebuffer);
            gl.FramebufferTexture2D(Framebuffer, 0x8CE0, Texture2D, target, 0);
            if (gl.CheckFramebufferStatus(Framebuffer) != 0x8CD5) throw new InvalidOperationException("GPU 校验帧缓冲不可用。");
            Draw(framebuffer, request.Width, request.Height, false); gl.Finish();
            var raw = new byte[checked(request.Width * request.Height * 4)]; pixelStore(0x0D05, 1);
            fixed (byte* pointer = raw) readPixels(0, 0, request.Width, request.Height, Rgba, UnsignedByte, (IntPtr)pointer);
            Check("读取校验像素");
            var result = new byte[raw.Length]; var stride = request.Width * 4;
            for (var y = 0; y < request.Height; y++) Array.Copy(raw, (request.Height - y - 1) * stride, result, y * stride, stride);
            return result;
        }
        finally
        {
            gl.BindFramebuffer(Framebuffer, previous);
            if (framebuffer != 0) gl.DeleteFramebuffer(framebuffer); if (target != 0) gl.DeleteTexture(target);
            // Validation reuses the same shader/texture transport; the next display must upload its own source again.
            sourceWidth = sourceHeight = sourceInternalFormat = 0;
        }
    }

    public static float[] TextureRgba(WMColorGpuTexture description)
    {
        if (description.Channels is not (1 or 3 or 4)) throw new InvalidOperationException("不支持的 OCIO 纹理通道数。");
        var count = checked(Math.Max(1, description.Width) * Math.Max(1, description.Height) * Math.Max(1, description.Depth));
        if (description.Values.Length != checked(count * description.Channels)) throw new InvalidOperationException("OCIO 纹理数据长度不匹配。");
        if (description.Channels == 4) return description.Values;
        var result = new float[checked(count * 4)];
        for (var i = 0; i < count; i++)
        {
            for (var channel = 0; channel < description.Channels; channel++) result[i * 4 + channel] = description.Values[i * description.Channels + channel];
            result[i * 4 + 3] = 1;
        }
        return result;
    }
    public static float[] ColumnMajorMatrix(float[] values)
    {
        if (values.Length != 9) throw new InvalidOperationException("OCIO 白平衡矩阵尺寸无效。");
        return [values[0], values[3], values[6], values[1], values[4], values[7], values[2], values[5], values[8]];
    }
    private void UploadTexture(WMColorGpuTexture description, int unit)
    {
        if (unit >= MaximumTextureUnits) throw new PlatformNotSupportedException("OCIO 纹理数量超过 GPU 上限。");
        var target = description.Dimension == WMColorGpuTextureDimension.Texture3D ? Texture3D : Texture2D;
        var w = Math.Max(1, description.Width); var h = Math.Max(1, description.Height); var d = Math.Max(1, description.Depth);
        var limit = target == Texture3D ? Maximum3DTextureSize : MaximumTextureSize;
        if (w > limit || h > limit || d > (target == Texture3D ? limit : 1)) throw new PlatformNotSupportedException("OCIO LUT 尺寸超过 GPU 上限。");
        if (!textures.TryGetValue(description.SamplerName, out var item) || item.Target != target)
        {
            if (item is not null) gl.DeleteTexture(item.Id);
            item = new Texture(gl.GenTexture(), target); textures[description.SamplerName] = item;
        }
        gl.ActiveTexture(Texture0 + unit); gl.BindTexture(target, item.Id); Parameters(target, description.Interpolation == 1);
        var sameSize = item.Width == w && item.Height == h && item.Depth == d;
        // Different OCIO looks can reuse the same shader, sampler name and LUT dimensions.
        var isDynamic = description.SamplerName.StartsWith("wm_dynamic_", StringComparison.Ordinal);
        if (isDynamic || !sameSize || item.Channels != description.Channels ||
            !description.Values.AsSpan().SequenceEqual(item.Values))
        {
            var data = TextureRgba(description);
            fixed (float* pointer = data)
            {
                if (target == Texture3D)
                {
                    if (sameSize) subImage3D(target, 0, 0, 0, 0, w, h, d, Rgba, Float, (IntPtr)pointer);
                    else image3D(target, 0, Rgba32F, w, h, d, 0, Rgba, Float, (IntPtr)pointer);
                }
                else if (sameSize) subImage2D(target, 0, 0, 0, w, h, Rgba, Float, (IntPtr)pointer);
                else gl.TexImage2D(target, 0, Rgba32F, w, h, 0, Rgba, Float, (IntPtr)pointer);
            }
            if (sameSize) updates++; else allocations++;
            item.Width = w; item.Height = h; item.Depth = d; item.Channels = description.Channels;
            item.Values = isDynamic ? null : description.Values;
        }
        var location = gl.GetUniformLocationString(program, description.SamplerName); if (location >= 0) uniformInt(location, unit);
    }
    private void Parameters(int target, bool nearest)
    {
        gl.TexParameteri(target, 0x2801, nearest ? 0x2600 : 0x2601); gl.TexParameteri(target, 0x2800, nearest ? 0x2600 : 0x2601);
        gl.TexParameteri(target, 0x2802, 0x812F); gl.TexParameteri(target, 0x2803, 0x812F);
        if (target == Texture3D) gl.TexParameteri(target, 0x8072, 0x812F);
    }
    private void SetUniform(WMColorGpuUniform uniform)
    {
        var location = gl.GetUniformLocationString(program, uniform.Name); if (location < 0) return;
        var values = uniform.Values;
        var required = uniform.Type switch { WMColorGpuUniformType.Float or WMColorGpuUniformType.Bool => 1, WMColorGpuUniformType.Float3 => 3, WMColorGpuUniformType.Matrix3 => 9, _ => 0 };
        if (values.Length < required) throw new InvalidOperationException("OCIO Uniform 数据长度不足。");
        fixed (float* pointer = values)
        {
            switch (uniform.Type)
            {
                case WMColorGpuUniformType.Float: gl.Uniform1f(location, values[0]); break;
                case WMColorGpuUniformType.Bool: uniformInt(location, values[0] == 0 ? 0 : 1); break;
                case WMColorGpuUniformType.Float3: uniform3(location, 1, pointer); break;
                case WMColorGpuUniformType.FloatVector: uniformFloats(location, values.Length, pointer); break;
                case WMColorGpuUniformType.IntVector:
                    var integers = values.Select(value => (int)value).ToArray(); fixed (int* ip = integers) uniformInts(location, integers.Length, ip); break;
                case WMColorGpuUniformType.Matrix3:
                    var matrix = ColumnMajorMatrix(values); fixed (float* mp = matrix) uniformMatrix(location, 1, 0, mp); break;
                default: throw new InvalidOperationException("不支持的 OCIO Uniform 类型。");
            }
        }
        uniforms++;
    }
    private void BindGeometry()
    {
        gl.BindVertexArray(vertexArray); gl.BindBuffer(ArrayBuffer, vertexBuffer);
        var position = gl.GetAttribLocationString(program, "a_position");
        if (position < 0) throw new InvalidOperationException("OCIO Shader 缺少顶点输入。");
        gl.EnableVertexAttribArray(position); gl.VertexAttribPointer(position, 2, Float, 0, 0, IntPtr.Zero);
    }
    private int Compile(int type, string source)
    {
        var shader = gl.CreateShader(type);
        try
        {
            var error = gl.CompileShaderAndGetError(shader, source);
            if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException("OCIO Shader 编译失败：" + error);
            return shader;
        }
        catch { gl.DeleteShader(shader); throw; }
    }
    private int Integer(int name) { var value = 0; getInteger(name, &value); return value; }
    private void Check(string stage) { var error = getError(); if (error != 0) throw new InvalidOperationException($"{stage}失败（OpenGL 0x{error:X}）。"); }
    private T Proc<T>(string name) where T : Delegate
    { var pointer = gl.GetProcAddress(name); if (pointer == IntPtr.Zero) throw new PlatformNotSupportedException("GPU 缺少 " + name); return Marshal.GetDelegateForFunctionPointer<T>(pointer); }
    private void DeleteProgram()
    {
        if (program != 0) gl.DeleteProgram(program); program = 0; shaderKey = null;
        foreach (var item in textures.Values) gl.DeleteTexture(item.Id); textures.Clear();
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; DeleteProgram(); ReleaseHistogramTarget();
        if (sourceTexture != 0) gl.DeleteTexture(sourceTexture); if (vertexBuffer != 0) gl.DeleteBuffer(vertexBuffer); if (vertexArray != 0) gl.DeleteVertexArray(vertexArray);
        sourceTexture = vertexBuffer = vertexArray = 0;
    }
    private sealed class Texture(int id, int target)
    { public int Id = id, Target = target, Width, Height, Depth, Channels; public float[]? Values; }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void GetInteger(int name, int* value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int GetError();
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void UniformInt(int location, int value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void UniformFloats(int location, int count, float* values);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void UniformInts(int location, int count, int* values);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void UniformMatrix(int location, int count, byte transpose, float* values);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Image3D(int target, int level, int format, int width, int height, int depth, int border, int channels, int type, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void SubImage2D(int target, int level, int x, int y, int width, int height, int format, int type, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void SubImage3D(int target, int level, int x, int y, int z, int width, int height, int depth, int format, int type, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void ReadPixels(int x, int y, int width, int height, int format, int type, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void PixelStore(int name, int value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void BlendSeparate(int sourceRgb, int destinationRgb, int sourceAlpha, int destinationAlpha);
}
