namespace TqkLibrary.Scrcpy.Enums
{
    /// <summary>
    /// Kind of an Android display, as reported by <c>--list-displays</c> (scrcpy 5.1+).
    /// </summary>
    public enum DisplayType
    {
        /// <summary>
        /// Built-in screen.
        /// </summary>
        Internal,
        /// <summary>
        /// External screen (HDMI, DisplayPort...).
        /// </summary>
        External,
        /// <summary>
        /// Wireless (Wi-Fi) display.
        /// </summary>
        Wifi,
        /// <summary>
        /// Simulated overlay display.
        /// </summary>
        Overlay,
        /// <summary>
        /// Virtual display.
        /// </summary>
        Virtual
    }
}
