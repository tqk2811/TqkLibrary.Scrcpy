using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using TqkLibrary.Scrcpy.Attributes;
using TqkLibrary.Scrcpy.Enums;
using TqkLibrary.Scrcpy.Interfaces;

namespace TqkLibrary.Scrcpy.Configs
{
    /// <summary>
    /// scrcpy server (device-side) configuration: which streams to enable plus their video/audio/camera
    /// options and how the session behaves.
    /// </summary>
    public class ScrcpyServerConfig : IConfig
    {
        /// <summary>
        /// Device-side behaviour options (show touches, stay awake, power).
        /// </summary>
        public AndroidConfig? AndroidConfig { get; set; } = new AndroidConfig();

        /// <summary>
        /// Video stream options, used for both the display and the camera source.
        /// </summary>
        public VideoConfig? VideoConfig { get; set; } = new VideoConfig();

        /// <summary>
        /// Audio stream options.
        /// </summary>
        public AudioConfig? AudioConfig { get; set; } = new AudioConfig();

        /// <summary>
        /// Camera capture options (used when the video source is a camera).
        /// </summary>
        public CameraConfig? CameraConfig { get; set; } = new CameraConfig();

        /// <summary>
        /// Enable video stream<br></br>
        /// Default: true
        /// </summary>
        [OptionName("video")]
        public bool IsVideo { get; set; } = true;

        /// <summary>
        /// Source of the video stream: the device display or a camera.<br></br>
        /// Default: Display
        /// </summary>
        [OptionName("video_source")]
        public VideoSource VideoSource { get; set; } = VideoSource.Display;

        /// <summary>
        /// Turn on for use <see cref="Scrcpy.Control"/><br>
        /// </br>Default: true
        /// </summary>
        [OptionName("control")]
        public bool IsControl { get; set; } = true;

        /// <summary>
        /// Verbosity of the scrcpy server log.<br></br>
        /// Default: Info
        /// </summary>
        [OptionName("log_level")]
        public LogLevel LogLevel { get; set; } = LogLevel.Info;

        //Only use 31 bits to avoid issues with signed values on the Java-side
        /// <summary>
        /// scrcpy connection id<br></br>
        /// 31-bit non-negative value, or -1
        /// </summary>
        [OptionName("scid")]
        public int SCID { get; set; } = -1;

        /// <summary>
        /// Automatically keep the device and computer clipboards in sync.<br></br>
        /// Default: false
        /// </summary>
        [OptionName("clipboard_autosync")]
        public bool ClipboardAutosync { get; set; } = false;

        /// <summary>
        /// Run the server's cleanup step on exit to restore device settings changed during the session
        /// (show touches, stay awake, ...).<br></br>
        /// Default: false
        /// </summary>
        [OptionName("cleanup")]
        public bool Cleanup { get; set; } = false;

        /// <summary>
        /// if true: Use Adb Forward instead of Adb Reverse<br></br>
        /// Default: false
        /// </summary>
        [OptionName("tunnel_forward")]
        internal bool TunnelForward { get; } = false;

        //https://github.com/Genymobile/scrcpy/blob/21df2c240e544b1c1eba7775e1474c1c772be04b/server/src/main/java/com/genymobile/scrcpy/ScreenInfo.java#L83
        /// <summary>
        /// Limits the longer side of the captured video to this many pixels, preserving aspect ratio
        /// (the shorter side scales down proportionally, rounded to a multiple of 8). Maps to scrcpy's
        /// <c>--max-size</c>. Lowering it cuts client-side decode and GPU memory load — most useful when
        /// mirroring many devices at once — at the cost of a softer image.<br></br>
        /// Default: 0 (no limit — capture at the device's native resolution).
        /// </summary>
        [OptionName("max_size")]
        public int MaxSize { get; set; } = 0;

        /// <summary>
        /// Turn the screen off after this delay (in milliseconds). -1 means no timeout (default).<br></br>
        /// scrcpy 3.0 (--screen-off-timeout)
        /// </summary>
        [OptionName("screen_off_timeout")]
        public int ScreenOffTimeout { get; set; } = -1;

        /// <summary>
        /// Create a new virtual display with the specified resolution and optional DPI.<br></br>
        /// Format: [&lt;width&gt;x&lt;height&gt;][/&lt;dpi&gt;] e.g. "1920x1080/320", or "" for the size and DPI of the main display.<br></br>
        /// Default: null (omit — use physical display)<br></br>
        /// scrcpy 3.0 (--new-display)
        /// </summary>
        [OptionName("new_display")]
        public string? NewDisplay { get; set; }

        /// <summary>
        /// Show system decorations on the virtual display.<br></br>
        /// Set to false to pass vd_system_decorations=false (--no-vd-system-decorations).<br></br>
        /// Default: true (omit)<br></br>
        /// scrcpy 3.0
        /// </summary>
        public bool VdSystemDecorations { get; set; } = true;

        /// <summary>
        /// Destroy the content (move tasks to the main display) when the virtual display is closed.<br></br>
        /// Set to false to pass vd_destroy_content=false (--no-vd-destroy-content).<br></br>
        /// Default: true (omit)<br></br>
        /// scrcpy 3.1
        /// </summary>
        public bool VdDestroyContent { get; set; } = true;

        // Characters the official client forbids in server parameters (validate_string in server.c):
        // the arguments go through "adb shell" unescaped.
        static readonly char[] _forbiddenArgumentChars = " ;'\"*$?&`#\\|<>[]{}()!~\r\n".ToCharArray();

        string? _vdName;

        /// <summary>
        /// Name of the virtual display created by <see cref="NewDisplay"/>.<br></br>
        /// Must not contain spaces or shell special characters.<br></br>
        /// Default: null (omit — the server default is "scrcpy")<br></br>
        /// scrcpy 5.1 (--vd-name)
        /// </summary>
        /// <exception cref="ArgumentException">The value contains a forbidden character.</exception>
        [OptionName("vd_name")]
        public string? VdName
        {
            get => _vdName;
            set
            {
                if (value is not null && value.IndexOfAny(_forbiddenArgumentChars) >= 0)
                    throw new ArgumentException($"Invalid character in virtual display name: {value}", nameof(value));
                _vdName = value;
            }
        }

        /// <summary>
        /// Run the virtual display created by <see cref="NewDisplay"/> in desktop mode.<br></br>
        /// Requires <see cref="VdSystemDecorations"/> to stay true (the official client rejects the combination).<br></br>
        /// Default: false (omit)<br></br>
        /// scrcpy 5.2 (--vd-desktop-mode)
        /// </summary>
        [OptionName("vd_desktop_mode")]
        public bool VdDesktopMode { get; set; } = false;

        /// <summary>
        /// Set the policy for the IME (input method, e.g. soft keyboard) on the captured display.<br></br>
        /// Default: null (omit — server default)<br></br>
        /// scrcpy 3.2 (--display-ime-policy)
        /// </summary>
        [OptionName("display_ime_policy")]
        public DisplayImePolicy? DisplayImePolicy { get; set; }

        /// <summary>
        /// Keep the device "active" (prevent the captured display from going idle/dimming) while scrcpy is running.<br></br>
        /// Default: false (omit)<br></br>
        /// scrcpy 4.0 (--keep-active)
        /// </summary>
        [OptionName("keep_active")]
        public bool KeepActive { get; set; } = false;

        /// <summary>
        /// Ignore the encoder's advertised size/frame-rate limits when configuring the video encoder.<br></br>
        /// By default the server clamps the capture size to what the encoder reports as supported; enable
        /// this when the reported constraints are wrong and prevent capturing at the wanted resolution
        /// (encoding may then fail on devices whose constraints were real).<br></br>
        /// Default: false (omit)<br></br>
        /// scrcpy 4.1 (--ignore-video-encoder-constraints)
        /// </summary>
        [OptionName("ignore_video_encoder_constraints")]
        public bool IgnoreVideoEncoderConstraints { get; set; } = false;


        /// <summary>
        /// Protocol/version string sent to the server; must match the deployed scrcpy-server.jar.
        /// </summary>
        public string ScrcpyServerVersion { get; } = Constant.ScrcpyServerVersion;

        IEnumerable<string> _GetArguments()
        {
            yield return ScrcpyServerVersion;
            yield return this._GetArgument(x => x.IsVideo, !IsVideo);
            yield return this._GetArgument(x => x.IsControl, !IsControl);
            yield return this._GetArgument(x => x.SCID, x => x != -1, x => $"{SCID & 0x7FFFFFFF:X4}".ToLowerInvariant());
            yield return this._GetArgument(x => x.ClipboardAutosync, !ClipboardAutosync);
            yield return this._GetArgument(x => x.Cleanup, !Cleanup);
            yield return this._GetArgument(x => x.TunnelForward, TunnelForward);
            yield return this._GetArgument(x => x.MaxSize, x => x > 0);
            yield return this._GetArgument(x => x.ScreenOffTimeout, x => x != -1);
            yield return this._GetArgument(x => x.NewDisplay, x => x is not null, x => x!.Trim());
            if (!VdSystemDecorations)
                yield return "vd_system_decorations=false";
            if (!VdDestroyContent)
                yield return "vd_destroy_content=false";
            yield return this._GetArgument(x => x.VdName, x => !string.IsNullOrEmpty(x));
            yield return this._GetArgument(x => x.VdDesktopMode, VdDesktopMode);
            if (DisplayImePolicy.HasValue)
                yield return $"display_ime_policy={DisplayImePolicy.Value.ToString().ToLowerInvariant()}";
            yield return this._GetArgument(x => x.KeepActive, KeepActive);
            yield return this._GetArgument(x => x.IgnoreVideoEncoderConstraints, IgnoreVideoEncoderConstraints);
            if (IsVideo) yield return this._GetArgument(x => x.VideoSource, x => x != VideoSource.Display, x => x.ToString().ToLowerInvariant());
        }
        /// <summary>
        ///
        /// </summary>
        /// <returns></returns>
        public IEnumerable<string> GetArguments()
        {
            if (AndroidConfig is null) AndroidConfig = new AndroidConfig();
            if (AudioConfig is null) AudioConfig = new AudioConfig();

            IEnumerable<string> result = _GetArguments()
                .Concat(AndroidConfig.GetArguments())
                .Concat(AudioConfig.GetArguments());

            if (IsVideo)
            {
                switch (VideoSource)
                {
                    case VideoSource.Camera:
                        if (CameraConfig is null) CameraConfig = new CameraConfig();
                        result = result.Concat(CameraConfig.GetArguments());
                        if (VideoConfig is not null)
                            result = result.Concat(VideoConfig.GetArguments(VideoSource.Camera));
                        break;

                    case VideoSource.Display:
                        if (VideoConfig is null) VideoConfig = new VideoConfig();
                        result = result.Concat(VideoConfig.GetArguments());
                        break;

                    default:
                        throw new System.NotSupportedException(VideoSource.ToString());
                }
            }
            return result.Where(x => !string.IsNullOrWhiteSpace(x));
        }
    }
}
