using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using TqkLibrary.Scrcpy.Attributes;
using TqkLibrary.Scrcpy.Enums;
using TqkLibrary.Scrcpy.Interfaces;

namespace TqkLibrary.Scrcpy.Configs
{
    /// <summary>
    /// Camera capture configuration, used when <see cref="ScrcpyServerConfig.VideoSource"/> is
    /// <see cref="VideoSource.Camera"/>.
    /// </summary>
    public class CameraConfig : IConfig
    {
        /// <summary>
        /// Id of the camera to capture from (as reported in the device's camera list); 0 is a valid id.<br></br>
        /// When set, the server uses exactly this camera, ignores <see cref="CameraFacing"/>, and fails if
        /// the device has no such id.<br></br>
        /// default: null (omit: the server takes the first camera matching <see cref="CameraFacing"/>, or
        /// the device's first camera when that is <see cref="CameraFacing.Any"/>)
        /// </summary>
        [OptionName("camera_id")]
        public int? CameraId { get; set; }
        /// <summary>
        /// Capture resolution. When set, the server uses it as is, whichever way the camera was selected,
        /// and ignores <see cref="CameraAr"/> and <see cref="ScrcpyServerConfig.MaxSize"/>.<br></br>
        /// Null lets the server pick the largest size of the selected camera that fits those two.<br></br>
        /// default: null
        /// </summary>
        [OptionName("camera_size")]
        public Size? CameraSize { get; set; }
        /// <summary>
        /// Select the camera by which way it faces (front / back / external).
        /// Ignored by the server when <see cref="CameraId"/> is set.<br></br>
        /// default: <see cref="CameraFacing.Any"/> (omit, the server has no value for it)
        /// </summary>
        [OptionName("camera_facing")]
        public CameraFacing CameraFacing { get; set; } = CameraFacing.Any;
        /// <summary>
        /// Capture aspect ratio used to pick a size of the selected camera: "16:9", "4:3", a float like "1.6"
        /// or "sensor"; null accepts any. Ignored by the server when <see cref="CameraSize"/> is set.<br></br>
        /// default: null
        /// </summary>
        [OptionName("camera_ar")]
        public string? CameraAr { get; set; } = null;
        /// <summary>
        /// Camera capture frame rate; 0 uses the device default.<br></br>
        /// default: 0
        /// </summary>
        [OptionName("camera_fps")]
        public int Camerafps { get; set; } = 0;
        /// <summary>
        /// Enable high-speed capture mode (higher fps, limited to specific resolutions/features).<br></br>
        /// default: false
        /// </summary>
        [OptionName("camera_high_speed")]
        public bool CameraHighSpeed { get; set; } = false;

        /// <summary>
        /// Set the camera zoom (a multiplicative factor, e.g. 2.0 for 2x).<br></br>
        /// default: 1 (omit)<br></br>
        /// scrcpy 4.0 (--camera-zoom)
        /// </summary>
        public float CameraZoom { get; set; } = 1;

        /// <summary>
        /// Turn the camera torch (flashlight) on.<br></br>
        /// default: false<br></br>
        /// scrcpy 4.0 (--camera-torch)
        /// </summary>
        [OptionName("camera_torch")]
        public bool CameraTorch { get; set; } = false;

        /// <summary>
        ///
        /// </summary>
        /// <returns></returns>
        public IEnumerable<string> GetArguments()
        {
            yield return this._GetArgument(x => x.CameraId, x => x.HasValue);
            yield return this._GetArgument(x => x.CameraSize);
            yield return this._GetArgument(x => x.CameraFacing, x => x != CameraFacing.Any, x => x.ToString().ToLowerInvariant());
            yield return this._GetArgument(x => x.CameraAr, x => !string.IsNullOrWhiteSpace(x));
            yield return this._GetArgument(x => x.Camerafps, x => x > 0);
            yield return this._GetArgument(x => x.CameraHighSpeed, CameraHighSpeed);
            yield return this._GetArgument(x => x.CameraTorch, CameraTorch);
            // camera_zoom is a float (not supported by _GetArgument); emit manually when non-default.
            if (CameraZoom != 1)
                yield return $"camera_zoom={CameraZoom.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        }
    }
}
