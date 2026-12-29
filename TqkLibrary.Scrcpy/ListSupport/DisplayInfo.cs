using System.Drawing;
using TqkLibrary.Scrcpy.Enums;

namespace TqkLibrary.Scrcpy.ListSupport
{
    /// <summary>
    /// 
    /// </summary>
    public class DisplayInfo
    {
        /// <summary>
        /// 
        /// </summary>
        public string? Display { get; set; }
        /// <summary>
        /// 
        /// </summary>
        public Size Size { get; set; }
        /// <summary>
        /// Density in dpi, null if not reported (scrcpy 5.1+).
        /// </summary>
        public int? Dpi { get; set; }
        /// <summary>
        /// Kind of display, null if not reported (scrcpy 5.1+).
        /// </summary>
        public DisplayType? Type { get; set; }
        /// <summary>
        /// Display name, null if not reported (scrcpy 5.1+).
        /// </summary>
        public string? Name { get; set; }

        /// <summary>
        /// 
        /// </summary>
        /// <returns></returns>
        public override string ToString()
        {
            string result = $"{nameof(Display)}: {Display} - {nameof(Size)}: {Size.Width}x{Size.Height}";
            if (Dpi.HasValue) result += $" - {nameof(Dpi)}: {Dpi}";
            if (Type.HasValue) result += $" - {nameof(Type)}: {Type}";
            if (Name is not null) result += $" - {nameof(Name)}: {Name}";
            return result;
        }
    }
}
