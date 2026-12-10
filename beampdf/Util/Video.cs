using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace beampdf;

/// <summary>
/// Loads video from file using ffmpeg and renders its frames to a WriteableBitmap
/// </summary>
public unsafe class Video : IDisposable
{
    bool disposedValue;

    readonly string filename;
    bool loop;

    readonly AVPixelFormat format;
    SwsContext* swsContext;
    byte* pixels;
    AVPacket* packet;
    AVFrame* frame;
    AVFormatContext* formatCtx;
    readonly int streamIndex;
    AVCodecContext* codecCtx;

    readonly WriteableBitmap bitmap;

    /// <summary>
    /// 1-based index of the currently displayed frame, or 0 if no frame has yet been displayed.
    /// </summary>
    public int CurrentFrameIndex { get; private set; } = 0;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public double FrameTimeMs { get; private set; }

    public WriteableBitmap CurrentFrame => bitmap;

    static Video()
    {
        DynamicallyLoadedBindings.FunctionResolver = new FFmpegFunctionResolver();
        DynamicallyLoadedBindings.Initialize(); // TODO fail gracefully and skip videos instead

        ffmpeg.av_log_set_level(ffmpeg.AV_LOG_ERROR);
    }

    public Video(string filename, bool loop)
    {
        this.filename = filename;
        this.loop = loop;

        AVFormatContext* formatCtx_ = null;
        ffmpeg.avformat_open_input(&formatCtx_, filename, null, null);
        formatCtx = formatCtx_;

        ffmpeg.avformat_find_stream_info(formatCtx, null);

        AVCodec* codec = null;
        streamIndex = ffmpeg.av_find_best_stream(
            formatCtx,
            AVMediaType.AVMEDIA_TYPE_VIDEO,
            -1,
            -1,
            &codec,
            0
        );
        AVStream* stream = formatCtx->streams[streamIndex];

        codecCtx = ffmpeg.avcodec_alloc_context3(codec);
        ffmpeg.avcodec_parameters_to_context(codecCtx, stream->codecpar);
        ffmpeg.avcodec_open2(codecCtx, codec, null);

        Width = stream->codecpar->width;
        Height = stream->codecpar->height;
        format = (AVPixelFormat)stream->codecpar->format;

        swsContext = ffmpeg.sws_getContext(
            Width,
            Height,
            format,
            Width,
            Height,
            AVPixelFormat.AV_PIX_FMT_BGRA,
            (int)SwsFlags.SWS_POINT,
            null,
            null,
            null
        );

        bitmap = new WriteableBitmap(
            new PixelSize(Width, Height),
            new Vector(96, 96),
            PixelFormats.Bgra8888,
            AlphaFormat.Opaque
        );

        pixels = (byte*)ffmpeg.av_malloc((ulong)(Width * Height * 4 + 1024));

        packet = ffmpeg.av_packet_alloc();
        frame = ffmpeg.av_frame_alloc();

        AVRational fps = ffmpeg.av_guess_frame_rate(formatCtx, stream, null);
        FrameTimeMs = 1000.0 * fps.den / fps.num;
    }

    /// <summary>
    /// Decodes the next frame and writes it to the output bitmap.
    /// </summary>
    /// <returns>false if the end was reached or an error occured</returns>
    [MethodImpl(MethodImplOptions.Synchronized)]
    public bool DecodeNextFrame()
    {
        if (disposedValue)
            return false;

        while (true)
        {
            if (ffmpeg.av_read_frame(formatCtx, packet) < 0)
            {
                if (loop)
                {
                    SeekBegin();
                    if (ffmpeg.av_read_frame(formatCtx, packet) < 0)
                        return false;
                }
                else
                    return false;
            }

            // Read frames until we get one for our video stream
            if (packet->stream_index != streamIndex)
                continue;

            ffmpeg.avcodec_send_packet(codecCtx, packet);
            ffmpeg.avcodec_receive_frame(codecCtx, frame);

            // We use sws_scale as an easy way to match pixel formats etc
            byte*[] srcData = frame->data;
            int[] srcLines = frame->linesize;
            var pixelsArray = new byte*[4] { pixels, null, null, null };
            var pixelsLines = new int[4] { Width * 4, 0, 0, 0 };
            ffmpeg.sws_scale(swsContext, srcData, srcLines, 0, Height, pixelsArray, pixelsLines);

            // Copy data to target bitmap
            using var fb = bitmap.Lock();
            byte* dst = (byte*)fb.Address;
            for (int y = 0; y < Height; y++)
                Buffer.MemoryCopy(
                    pixels + y * Width * 4,
                    dst + y * fb.RowBytes,
                    fb.RowBytes,
                    Width * 4
                );

            ffmpeg.av_packet_unref(packet);

            CurrentFrameIndex++;

            return true;
        }
    }

    void SeekBegin()
    {
        ffmpeg.av_seek_frame(formatCtx, -1, 0, ffmpeg.AVSEEK_FLAG_BACKWARD);
        ffmpeg.avcodec_flush_buffers(codecCtx);
    }

    /// <summary>
    /// Seek to beginning
    /// </summary>
    public void Reset()
    {
        SeekBegin();
        CurrentFrameIndex = 0;
    }

    [MethodImpl(MethodImplOptions.Synchronized)]
    protected virtual void Dispose(bool disposing)
    {
        if (!disposedValue)
        {
            var t = frame;
            ffmpeg.av_frame_free(&t);
            frame = null;

            var tp = packet;
            ffmpeg.av_packet_free(&tp);
            packet = null;

            ffmpeg.av_free(pixels);
            pixels = null;

            var ti = formatCtx;
            ffmpeg.avformat_close_input(&ti);
            formatCtx = null;

            var c = codecCtx;
            ffmpeg.avcodec_free_context(&c);
            codecCtx = null;

            ffmpeg.sws_freeContext(swsContext);
            swsContext = null;

            disposedValue = true;
        }
    }

    ~Video()
    {
        Dispose(disposing: false);
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    internal class FFmpegFunctionResolver : IFunctionResolver
    {
        public T GetFunctionDelegate<T>(
            string libraryName,
            string functionName,
            bool throwOnError = true
        )
        {
            string name = GetNativeLibraryName(libraryName, ffmpeg.LibraryVersionMap[libraryName]);
            var lib = NativeLibrary.Load(name);
            var ptr = NativeLibrary.GetExport(lib, functionName);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(ptr, typeof(T));
        }

        private static string GetNativeLibraryName(string libraryName, int version) =>
            OperatingSystem.IsWindows() ? $"{libraryName}-{version}.dll"
            : OperatingSystem.IsMacOS() ? $"lib{libraryName}.{version}.dylib"
            : $"lib{libraryName}.so.{version}";
    }
}
