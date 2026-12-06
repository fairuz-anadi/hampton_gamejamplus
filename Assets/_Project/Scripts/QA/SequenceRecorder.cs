#if UNITY_EDITOR
using System.Diagnostics;
using System.Linq;
using Unity.Collections;
using UnityEngine;

/// <summary>
/// Films the game as the player sees it, HUD and overlays included, one frame per game frame, for the QA replays
/// (OverboardReplay). Editor only: compiled out of every build. While started, Time.captureFramerate fixes each frame
/// to 1/fps of game time (unscaled time too), so slow headless rendering still gives smooth, real-speed footage.
/// Frames are piped raw into ffmpeg; sound comes from AudioRenderer (the game's own mix) into a raw file beside it.
/// Recording can pause (game keeps running, nothing written) so dead time between moments can be cut out.
/// </summary>
[DefaultExecutionOrder(10000)] // after every camera driver (OverboardThrow is 300), just before the frame renders
public class SequenceRecorder : MonoBehaviour
{
    public static SequenceRecorder Instance { get; private set; }

    public bool Recording;               // write this frame? (false = paused: the game runs on, nothing is kept)
    public int Fps { get; private set; }
    public int FramesWritten { get; private set; }
    public float VideoTime => FramesWritten / (float)Mathf.Max(1, Fps);
    public long AudioSamplesWritten { get; private set; }
    public float AudioPeak { get; private set; }
    public int SampleRate { get; private set; }
    public int Channels { get; private set; }
    public string Error { get; private set; }

    int width, height;
    Process ffmpeg;
    System.IO.Stream pipe;
    System.IO.BinaryWriter audio;
    RenderTexture rt;
    Texture2D tex;
    byte[] buffer;
    int lastFrame = -1;
    readonly Stopwatch clock = Stopwatch.StartNew();
    double frameMark = -1;
    public int FramesRecorded { get; private set; }   // frames whose real length was measured
    public int FramesLate { get; private set; }       // ...of which ran past their slot (real time ran ahead of the film)
    public float WorstFrame { get; private set; }

    public static SequenceRecorder Begin(string ffmpegExe, string videoPath, string audioPath, int width, int height, int fps)
    {
        var go = new GameObject("[SequenceRecorder]");
        DontDestroyOnLoad(go);
        var r = go.AddComponent<SequenceRecorder>();
        Instance = r;
        r.width = width;
        r.height = height;
        r.Fps = fps;
        r.rt = new RenderTexture(width, height, 24);
        r.tex = new Texture2D(width, height, TextureFormat.RGB24, false);
        r.buffer = new byte[width * height * 3];

        var psi = new ProcessStartInfo(ffmpegExe,
            $"-y -loglevel error -f rawvideo -pix_fmt rgb24 -s {width}x{height} -r {fps} -i - " +
            $"-vf vflip -c:v libx264 -preset ultrafast -crf 18 -pix_fmt yuv420p \"{videoPath}\"")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            CreateNoWindow = true,
        };
        r.ffmpeg = Process.Start(psi);
        r.pipe = r.ffmpeg.StandardInput.BaseStream;

        r.SampleRate = AudioSettings.outputSampleRate;
        r.Channels = AudioSettings.speakerMode == AudioSpeakerMode.Mono ? 1 : 2;
        r.audio = new System.IO.BinaryWriter(System.IO.File.Create(audioPath));
        Time.captureFramerate = fps;
        if (!AudioRenderer.Start()) r.Error = "AudioRenderer.Start() refused: no sound will be captured";
        return r;
    }

    void LateUpdate()
    {
        if (lastFrame == Time.frameCount) return;
        lastFrame = Time.frameCount;

        // The game's sound for this frame: it must be pulled every frame while AudioRenderer runs, kept or not.
        int n = AudioRenderer.GetSampleCountForCaptureFrame();
        if (n > 0)
        {
            using (var samples = new NativeArray<float>(n * Channels, Allocator.Temp))
            {
                AudioRenderer.Render(samples);
                if (Recording)
                {
                    for (int i = 0; i < samples.Length; i++)
                    {
                        float s = samples[i];
                        audio.Write(s);
                        if (s > AudioPeak) AudioPeak = s; else if (-s > AudioPeak) AudioPeak = -s;
                    }
                    AudioSamplesWritten += n;
                }
            }
        }
        if (Recording) WriteFrame();
        if (Recording) Pace(); else frameMark = -1;
    }

    /// <summary>
    /// Holds each recorded frame to exactly 1/fps of real time. Parts of the game run on unscaled (real) time, which
    /// captureFramerate does not fix (OverboardThrow, text pacing): with every frame one slot long, real time and film
    /// time agree, so those parts play at true speed too. Frames that took longer than a slot are counted.
    /// </summary>
    void Pace()
    {
        double slot = 1.0 / Fps;
        double now = clock.Elapsed.TotalSeconds;
        if (frameMark >= 0)
        {
            double took = now - frameMark;
            FramesRecorded++;
            if (took > slot * 1.1) FramesLate++;
            if (took > WorstFrame) WorstFrame = (float)took;
            while ((now = clock.Elapsed.TotalSeconds) < frameMark + slot)
            {
                double left = frameMark + slot - now;
                if (left > 0.002) System.Threading.Thread.Sleep(1);
            }
            frameMark = System.Math.Max(frameMark + slot, now - slot * 0.5); // never bank time after a late frame
        }
        else frameMark = now;
    }

    void WriteFrame()
    {
        var cam = Camera.allCameras.Where(c => c.enabled && c.targetTexture == null && c.gameObject.activeInHierarchy)
                                   .OrderByDescending(c => c.depth).FirstOrDefault();
        if (cam == null) return;
        var canvases = FindObjectsByType<Canvas>(FindObjectsSortMode.None)
            .Where(c => c.isRootCanvas && c.isActiveAndEnabled && c.renderMode == RenderMode.ScreenSpaceOverlay).ToList();
        cam.targetTexture = rt; // first, so the canvases lay out at the film's size
        foreach (var c in canvases) { c.renderMode = RenderMode.ScreenSpaceCamera; c.worldCamera = cam; c.planeDistance = cam.nearClipPlane + 0.05f; }
        Canvas.ForceUpdateCanvases();
        cam.Render();
        cam.targetTexture = null;
        foreach (var c in canvases) c.renderMode = RenderMode.ScreenSpaceOverlay;

        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        RenderTexture.active = prev;
        tex.GetRawTextureData<byte>().CopyTo(buffer);
        try { pipe.Write(buffer, 0, buffer.Length); FramesWritten++; }
        catch (System.Exception ex) { Error = "ffmpeg pipe: " + ex.Message; Recording = false; }
    }

    /// <summary>Stops filming and waits for ffmpeg to finish the file.</summary>
    public void End()
    {
        Recording = false;
        Time.captureFramerate = 0;
        AudioRenderer.Stop();
        audio?.Dispose();
        audio = null;
        try { pipe?.Close(); } catch { }
        if (ffmpeg != null && !ffmpeg.WaitForExit(120000)) Error = "ffmpeg did not finish in 2 minutes";
        if (rt != null) { rt.Release(); Destroy(rt); }
        if (tex != null) Destroy(tex);
        Instance = null;
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (Instance == this) { Instance = null; Time.captureFramerate = 0; }
    }
}
#endif
