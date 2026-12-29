using TqkLibrary.Scrcpy.Enums;

namespace TqkLibrary.Scrcpy
{
    /// <summary>
    /// Decides when one session has ended. Native reports the end of every stream (video, audio,
    /// control) separately, from the thread that is ending; only one of them may end the session.
    /// </summary>
    internal sealed class ScrcpySession
    {
        private readonly object _lock = new();
        private readonly bool _isAudioOnly;
        private bool _isEstablished;
        private bool _isEnded;
        private ScrcpyDisconnectSource? _endedWhileConnecting;

        public ScrcpySession(bool isAudioOnly)
        {
            _isAudioOnly = isAudioOnly;
        }

        /// <summary>
        /// Called for every stream that ends. While Connect is still running the end is only remembered,
        /// see <see cref="Establish"/>.
        /// </summary>
        /// <returns>true if the caller has to end the session: at most once per session.</returns>
        public bool OnStreamEnded(ScrcpyDisconnectSource source)
        {
            lock (_lock)
            {
                if (_isEnded)
                    return false;
                if (!_isEstablished)
                {
                    // A device that can't capture audio (before Android 11) closes that stream right away
                    // and the session goes on without it.
                    if (_isAudioOnly || source != ScrcpyDisconnectSource.Audio)
                        _endedWhileConnecting ??= source;
                    return false;
                }
                _isEnded = true;
                return true;
            }
        }

        /// <summary>
        /// Called once Connect has succeeded and no longer blocks another Connect. Never called when it
        /// failed, so that session is not reported.
        /// </summary>
        /// <returns>The stream that already ended, in which case the caller has to end the session;
        /// otherwise null.</returns>
        public ScrcpyDisconnectSource? Establish()
        {
            lock (_lock)
            {
                _isEstablished = true;
                _isEnded = _endedWhileConnecting.HasValue;
                return _endedWhileConnecting;
            }
        }
    }
}
