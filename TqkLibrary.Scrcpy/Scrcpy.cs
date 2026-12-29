using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using TqkLibrary.Scrcpy.Control;
using System.Threading;
using TqkLibrary.Scrcpy.Interfaces;
using TqkLibrary.Scrcpy.Configs;
using TqkLibrary.Scrcpy.ListSupport;
using TqkLibrary.Scrcpy.Helpers;
using TqkLibrary.Scrcpy.Enums;
using TqkLibrary.Scrcpy.Exceptions;
using System.IO;

namespace TqkLibrary.Scrcpy
{
    /// <summary>
    /// 
    /// </summary>
    public class Scrcpy : IDisposable
    {
        private readonly CountdownEvent countdownEvent = new CountdownEvent(1);
        private IntPtr _handle = IntPtr.Zero;
        internal IntPtr Handle { get { return _handle; } }

        /// <summary>
        /// 
        /// </summary>
        public string DeviceId { get; }

        /// <summary>
        /// 
        /// </summary>
        public string DeviceName => _deviceName;

        /// <summary>
        /// true while a session is active; false when disconnected or disposed.
        /// </summary>
        public bool IsConnected
        {
            get
            {
                bool result = false;
                if (countdownEvent.SafeTryAddCount())
                {
                    result = NativeWrapper.IsHaveScrcpyInstance(_handle);
                    countdownEvent.Signal();
                }
                return result;
            }
        }

        /// <summary>
        ///
        /// </summary>
        public Size ScreenSize
        {
            get
            {
                return GetScreenSize();
            }
        }

        /// <summary>
        /// 
        /// </summary>
        public IControl Control { get; }

        /// <summary>
        /// 
        /// </summary>
        public string LastClipboard { get; private set; } = string.Empty;
        /// <summary>
        /// 
        /// </summary>
        public bool IsClipboardAutoSync { get; private set; } = false;
        /// <summary>
        /// Raised once when a session that <see cref="Connect(ScrcpyConfig?)"/> established has ended: the
        /// server or device went away, or <see cref="Stop"/> or <see cref="Dispose()"/> was called on it.
        /// The argument is the first stream that ended.<br></br>
        /// The session is already stopped, so a handler can call <see cref="Connect(ScrcpyConfig?)"/>
        /// directly. It runs on a thread pool thread, possibly after <see cref="Stop"/> or
        /// <see cref="Dispose()"/> has returned. After <see cref="Stop"/> followed immediately by
        /// <see cref="Connect(ScrcpyConfig?)"/>, the event of the old session may therefore arrive while the
        /// new one is running. Once disposed, <see cref="Connect(ScrcpyConfig?)"/> throws
        /// <see cref="ObjectDisposedException"/>: a handler that reconnects must catch it itself, otherwise
        /// it is unhandled on the thread pool thread and ends the process.<br></br>
        /// Not raised when <see cref="Connect(ScrcpyConfig?)"/> returns false, nor when the device disables
        /// audio because it cannot capture it (before Android 11, for example): the session goes on without
        /// audio. If audio is the only stream, or if the device reports an audio configuration error, the
        /// session does end, with <see cref="ScrcpyDisconnectSource.Audio"/>.
        /// </summary>
        public event Action<ScrcpyDisconnectSource>? OnDisconnect;



        /// <summary>
        /// 
        /// </summary>
        /// <param name="deviceId"></param>
        public Scrcpy(string deviceId)
        {
            if (string.IsNullOrWhiteSpace(deviceId)) throw new ArgumentNullException(nameof(deviceId));
            this.DeviceId = deviceId;

            _handle = NativeWrapper.ScrcpyAlloc();

            Control = new ScrcpyControl(this);
            Control.OnClipboardReceived += Control_OnClipboardReceived;

            this.NativeOnDisconnectDelegate = onDisconnect;
            if (!this.RegisterDisconnectEvent(this.NativeOnDisconnectDelegate))
                throw new InvalidOperationException();

            this._uhdiOutputDelegate = UhdiOutputCallback;
            if (!this.RegisterUhdiOutputEvent(this._uhdiOutputDelegate))
                throw new InvalidOperationException();

            if (AppDomain.CurrentDomain.IsDefaultAppDomain())
                AppDomain.CurrentDomain.ProcessExit += TerminationHandler;
            else
                AppDomain.CurrentDomain.DomainUnload += TerminationHandler;//DomainUnload not fire on DefaultAppDomain
        }

        /// <summary>
        /// 
        /// </summary>
        ~Scrcpy()
        {
            Dispose(false);
        }

        /// <summary>
        /// 
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        private void TerminationHandler(object? sender, EventArgs e)
        {
            //fix crash on forgot dispose
            //when native disconnect, it will callback to NativeOnDisconnectDelegate. But domain was unload -> crash
            this.Dispose();
        }

        int _isDisposed = 0;
        private void Dispose(bool disposing)
        {
            if (Interlocked.CompareExchange(ref _isDisposed, 1, 0) != 0) return;

            if (AppDomain.CurrentDomain.IsDefaultAppDomain())
                AppDomain.CurrentDomain.ProcessExit -= TerminationHandler;
            else
                AppDomain.CurrentDomain.DomainUnload -= TerminationHandler;

            Stop();
            countdownEvent.Signal();
            countdownEvent.Wait();//TryAddCount will false if wait success
            if (_handle != IntPtr.Zero)
            {
                NativeWrapper.ScrcpyFree(_handle);
                _handle = IntPtr.Zero;
            }
            countdownEvent.Dispose();//TryAddCount will throw ObjectDisposeException
        }

        // 1 while a Connect call is running. A flag instead of a lock: Stop, Dispose and disconnect
        // callbacks never wait on it, so they cannot deadlock with a Connect in progress.
        private int _isConnecting = 0;

        // The session the native threads currently report to. Replaced only while no native instance
        // exists: stopping one joins its threads, so all callbacks of a session come before the next one.
        private volatile ScrcpySession? _session;
        // Makes "is it still the current session? then stop it" atomic with respect to Connect replacing
        // the session. Held while the native threads are joined, so their callbacks must never take it.
        private readonly object _sessionLock = new();

        /// <summary>
        /// Starts the scrcpy server on the device and connects to it.<br></br>
        /// Only one attempt runs at a time: a call made while another <see cref="Connect(ScrcpyConfig?)"/>
        /// is still running on this instance returns false immediately, without waiting for the other
        /// call and without touching the device.<br></br>
        /// When it returns false, <see cref="OnDisconnect"/> is not raised for the attempt.
        /// </summary>
        /// <param name="config">Null uses the defaults.</param>
        /// <returns>true if this call established the session; false if connecting failed, a session is
        /// already active, or another call is connecting.</returns>
        public bool Connect(ScrcpyConfig? config = null)
        {
            bool result = false;
            if (countdownEvent.TryAddCount())
            {
                // finally: an exception (bad config, socket error) must not leave the count held,
                // otherwise Dispose waits on countdownEvent forever.
                bool isOwner = false;
                ScrcpySession? session = null;
                try
                {
                    isOwner = Interlocked.CompareExchange(ref _isConnecting, 1, 0) == 0;
                    if (!isOwner)
                        return false;
                    // Native ScrcpyConnect refuses while an instance exists, so the attempt would only
                    // re-run adb reverse/push and start a second server process on the device for nothing.
                    if (NativeWrapper.IsHaveScrcpyInstance(_handle))
                        return false;
                    if (config == null) config = new ScrcpyConfig();
                    _adbPath = config.DeployConfig.AdbPath;
                    PhysicalScreenSizeCache = null;
                    ScrcpyNativeConfig nativeConfig = config.NativeConfig();
                    session = new ScrcpySession();
                    result = ConnectInternal(config, ref nativeConfig, session);
                    this.IsClipboardAutoSync = config.ServerConfig?.ClipboardAutosync ?? false;
                }
                finally
                {
                    if (isOwner) Volatile.Write(ref _isConnecting, 0);
                    // After _isConnecting is cleared: a handler that reconnects must not be refused
                    // because of this call.
                    if (result && session!.Establish() is ScrcpyDisconnectSource endedSource)
                        EndSession(session, endedSource);
                    countdownEvent.Signal();
                }
            }
            return result;
        }

        /// <summary>
        /// Push the local scrcpy server jar to the device.<br></br>
        /// The jar stays on the device between connections, so this only has to run once per device:
        /// push it here, then set <see cref="ScrcpyDeployConfig.ForcePush"/> to false so
        /// <see cref="Connect(ScrcpyConfig?)"/> skips the push.
        /// </summary>
        /// <param name="config">Where adb is, which jar to send and where it lands on the device.
        /// Pass <see cref="ScrcpyConfig.DeployConfig"/> of the config you connect with so both agree on
        /// the device path. Null uses the defaults.</param>
        /// <returns>true if <c>adb push</c> succeeded.</returns>
        public bool PushServer(ScrcpyDeployConfig? config = null)
        {
            if (config == null) config = new ScrcpyDeployConfig();
            return PushServerInternal(config, config.GetResolvedAndroidPath());
        }

        private bool PushServerInternal(ScrcpyDeployConfig config, string scrcpyServerAndroidPath)
        {
            return RunAdbSync(config.AdbPath, $"-s {DeviceId} push \"{config.ScrcpyServerPath}\" {scrcpyServerAndroidPath}") == 0;
        }

        private bool ConnectInternal(ScrcpyConfig config, ref ScrcpyNativeConfig nativeConfig, ScrcpySession session)
        {
            string scidPrefix = "localabstract:scrcpy";
            string ScrcpyServerAndroidPath = config.DeployConfig.GetResolvedAndroidPath();

            int scid = config.ServerConfig?.SCID ?? -1;
            if (scid != -1)
                scidPrefix += $"_{(scid & 0x7FFFFFFF):x8}";// the server builds its socket name with %08x

            int backlog = (nativeConfig.IsVideo ? 1 : 0) + (nativeConfig.IsAudio ? 1 : 0) + (nativeConfig.IsControl ? 1 : 0);

            // Create TCP listener on a free port chosen by the OS
            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start(backlog);
            try
            {
                return ConnectWithListener(config, ref nativeConfig, session, listener, scidPrefix, ScrcpyServerAndroidPath);
            }
            finally
            {
                // Accepted sockets are independent of the listener, so stopping it never affects the session.
                listener.Stop();
            }
        }

        private bool ConnectWithListener(
            ScrcpyConfig config,
            ref ScrcpyNativeConfig nativeConfig,
            ScrcpySession session,
            System.Net.Sockets.TcpListener listener,
            string scidPrefix,
            string ScrcpyServerAndroidPath)
        {
            ScrcpyDeployConfig deployConfig = config.DeployConfig;
            int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

            // adb setup
            RunAdbSync(deployConfig.AdbPath, $"-s {DeviceId} reverse --remove {scidPrefix}");
            if (deployConfig.ForcePush && !PushServerInternal(deployConfig, ScrcpyServerAndroidPath))
                return false;
            if (RunAdbSync(deployConfig.AdbPath, $"-s {DeviceId} reverse {scidPrefix} tcp:{port}") != 0)
                return false;

            bool connected = false;
            try
            {
                connected = StartServerAndConnect(config, ref nativeConfig, session, listener, ScrcpyServerAndroidPath);
                return connected;
            }
            finally
            {
                // RunAdbSync never throws, so neither the result nor an exception in flight is masked.
                if (!connected)
                    RunAdbSync(deployConfig.AdbPath, $"-s {DeviceId} reverse --remove {scidPrefix}", ReverseCleanupTimeoutMs);
            }
        }

        private bool StartServerAndConnect(
            ScrcpyConfig config,
            ref ScrcpyNativeConfig nativeConfig,
            ScrcpySession session,
            System.Net.Sockets.TcpListener listener,
            string ScrcpyServerAndroidPath)
        {
            ScrcpyDeployConfig deployConfig = config.DeployConfig;
            bool isVideo = nativeConfig.IsVideo;
            bool isAudio = nativeConfig.IsAudio;
            bool isControl = nativeConfig.IsControl;

            // Start scrcpy server process
            Process? serverProcess = StartAdbProcess(deployConfig.AdbPath,
                $"-s {DeviceId} shell CLASSPATH={ScrcpyServerAndroidPath} app_process / com.genymobile.scrcpy.Server {config}");
            if (serverProcess is null)
                return false;

            // Accept connections in order: video → audio → control
            // ReceiveTimeout does not apply to Accept, so AcceptSocket polls.
            int connectionTimeout = nativeConfig.ConnectionTimeout;
            Stopwatch acceptWatch = Stopwatch.StartNew();
            System.Net.Sockets.Socket? videoSock = null, audioSock = null, controlSock = null;
            System.Net.Sockets.Socket? firstSock = null;
            try
            {
                if (isVideo) { videoSock = AcceptSocket(listener, serverProcess, connectionTimeout, acceptWatch); firstSock = videoSock; }
                if (isAudio) { audioSock = AcceptSocket(listener, serverProcess, connectionTimeout, acceptWatch); firstSock ??= audioSock; }
                if (isControl) { controlSock = AcceptSocket(listener, serverProcess, connectionTimeout, acceptWatch); firstSock ??= controlSock; }
                if (connectionTimeout > 0) firstSock!.ReceiveTimeout = connectionTimeout;
            }
            catch
            {
                videoSock?.Close(); audioSock?.Close(); controlSock?.Close();
                try { serverProcess.Kill(); } catch { }
                serverProcess.Dispose();
                return false;
            }

            // Read 64-byte device name from first socket
            try
            {
                byte[] nameBytes = new byte[64];
                int total = 0;
                while (total < 64)
                {
                    int r = firstSock!.Receive(nameBytes, total, 64 - total, System.Net.Sockets.SocketFlags.None);
                    if (r <= 0) throw new Exception("Connection closed while reading device name");
                    total += r;
                }
                int len = Array.IndexOf(nameBytes, (byte)0);
                _deviceName = Encoding.ASCII.GetString(nameBytes, 0, len < 0 ? nameBytes.Length : len);
            }
            catch
            {
                videoSock?.Close(); audioSock?.Close(); controlSock?.Close();
                try { serverProcess.Kill(); } catch { }
                serverProcess.Dispose();
                return false;
            }

            IntPtr videoHandle = GetSocketHandle(videoSock);
            IntPtr audioHandle = GetSocketHandle(audioSock);
            IntPtr controlHandle = GetSocketHandle(controlSock);

            // Before the native threads start, as they report to it. Waits for a stop of the previous session.
            lock (_sessionLock)
                _session = session;

            bool connected = NativeWrapper.ScrcpyConnect(_handle, ref nativeConfig, videoHandle, audioHandle, controlHandle);
            if (connected)
            {
                _serverProcess = serverProcess;
                // C# owns the sockets; closed in Stop() after ScrcpyStop shuts them down
                _activeSockets = new[] { videoSock, audioSock, controlSock };
            }
            else
            {
                videoSock?.Close(); audioSock?.Close(); controlSock?.Close();
                try { serverProcess.Kill(); } catch { }
                serverProcess.Dispose();
            }
            return connected;
        }

        /// <summary>
        /// Accepts one connection, waiting at most until <paramref name="timeoutMs"/> has elapsed on
        /// <paramref name="watch"/> (shared by all accepts of one connect). A non-positive timeout sets no
        /// deadline. Either way the wait ends early once <paramref name="serverProcess"/> has exited.
        /// </summary>
        /// <exception cref="TimeoutException">No connection arrived before the deadline.</exception>
        /// <exception cref="ScrcpyException">The server process exited without connecting.</exception>
        private static System.Net.Sockets.Socket AcceptSocket(
            System.Net.Sockets.TcpListener listener, Process serverProcess, int timeoutMs, Stopwatch watch)
        {
            while (true)
            {
                // Read before polling: a connection made just before the process exited is then still
                // picked up by one more poll instead of being reported as a dead server.
                bool isExited = HasExited(serverProcess);
                long sliceMs = AcceptPollSliceMs;
                if (timeoutMs > 0)
                    sliceMs = Math.Min(sliceMs, Math.Max(0, timeoutMs - watch.ElapsedMilliseconds));

                if (listener.Server.Poll((int)sliceMs * 1000, System.Net.Sockets.SelectMode.SelectRead))
                    return listener.AcceptSocket();
                if (isExited)
                    throw new ScrcpyException("The scrcpy server process exited before connecting");
                if (timeoutMs > 0 && watch.ElapsedMilliseconds >= timeoutMs)
                    throw new TimeoutException("Timed out waiting for the scrcpy server to connect");
            }
        }

        private const int AcceptPollSliceMs = 100;

        private static bool HasExited(Process process)
        {
            try { return process.HasExited; }
            catch { return false; }// unknown: keep waiting for the connection or the deadline
        }

        private static IntPtr GetSocketHandle(System.Net.Sockets.Socket? socket)
        {
            if (socket is null) return new IntPtr(-1); // INVALID_SOCKET
            socket.ReceiveTimeout = 0;
            return socket.Handle; // C# retains ownership; C++ reads only
        }

        private const int AdbSyncTimeoutMs = 60000;
        // Best-effort cleanup after a failed connect, often because the device is gone: do not make
        // the caller (or a Dispose waiting for Connect) wait the full adb timeout again.
        private const int ReverseCleanupTimeoutMs = 5000;

        /// <returns>adb's exit code, or -1 when it could not run or timed out. Never throws.</returns>
        private static int RunAdbSync(string adbPath, string arguments, int timeoutMs = AdbSyncTimeoutMs)
        {
            try
            {
                using var p = new Process();
                p.StartInfo = new ProcessStartInfo(adbPath, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                p.Start();
                // A hung adb (offline device, stuck push) must not block Connect/PushServer - and through
                // countdownEvent also Dispose - forever.
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    return -1;
                }
                return p.ExitCode;
            }
            catch { return -1; }
        }

        private static Process? StartAdbProcess(string adbPath, string arguments)
        {
            try
            {
                var p = new Process();
                p.StartInfo = new ProcessStartInfo(adbPath, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                p.Start();
                return p;
            }
            catch { return null; }
        }

        private string _adbPath = "adb.exe";
        private string _deviceName = string.Empty;
        private Process? _serverProcess;
        private System.Net.Sockets.Socket?[]? _activeSockets;
        private readonly object _physicalScreenSizeLock = new();
        private Size? _physicalScreenSizeCache;

        // Size? is wider than a machine word, so an unlocked read could see half of a write.
        // Only guards the field: adb is always called outside the lock.
        private Size? PhysicalScreenSizeCache
        {
            get { lock (_physicalScreenSizeLock) return _physicalScreenSizeCache; }
            set { lock (_physicalScreenSizeLock) _physicalScreenSizeCache = value; }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <exception cref="ObjectDisposedException"></exception>
        public void Stop()
        {
            if (countdownEvent.SafeTryAddCount())
            {
                NativeWrapper.ScrcpyStop(_handle); // cancels all socket I/O and waits for the threads using it
                var sockets = Interlocked.Exchange(ref _activeSockets, null);
                if (sockets != null)
                    foreach (var s in sockets) s?.Close();
                var proc = Interlocked.Exchange(ref _serverProcess, null);
                if (proc != null)
                {
                    try { proc.Kill(); } catch { }
                    proc.Dispose();
                }
                countdownEvent.Signal();
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="swsFlag"></param>
        /// <returns><see cref="Bitmap"/>, or null when no frame is available or the native capture fails</returns>
        /// <exception cref="ObjectDisposedException"></exception>
        public Bitmap? GetScreenShot(SwsFlag swsFlag = SwsFlag.SWS_FAST_BILINEAR)
        {
            if (countdownEvent.TryAddCount())
            {
                try
                {
                    Size size = GetScreenSize();
                    if (size.Width <= 0 || size.Height <= 0) return null;

                    // Must reproduce FrameConventer::Convert exactly: `int fix_w = w + w % 16;`.
                    // The native side rejects the call when `linesizes[0] != lineSize`, so a padded
                    // width computed any other way makes GetScreenShot fail silently (returns null).
                    // Rounding up to the next multiple of 16 only happens to agree with the native
                    // formula when `w % 16` is 0 or 8 - which is why 1080-wide displays worked while
                    // e.g. a 1050-wide capture returned nothing at all.
                    int width = size.Width + size.Width % 16;
                    Size fix_size = new Size(width, size.Height);

                    Bitmap bitmap = new Bitmap(fix_size.Width, fix_size.Height, PixelFormat.Format32bppArgb);
                    bool isOk = false;
                    try
                    {
                        bool captured;
                        BitmapData bitmapData = bitmap.LockBits(new Rectangle(0, 0, fix_size.Width, fix_size.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                        try
                        {
                            //ARGB only
                            captured = NativeWrapper.ScrcpyGetScreenShot(
                                _handle,
                                bitmapData.Scan0,
                                fix_size.Width * fix_size.Height * 4,
                                size.Width,
                                size.Height,
                                fix_size.Width * 4,
                                swsFlag
                                );
                        }
                        finally
                        {
                            bitmap.UnlockBits(bitmapData);
                        }
                        // Native refused (no frame yet, line size mismatch): the bitmap is blank, not a screenshot.
                        if (!captured) return null;

                        if (size.Width != fix_size.Width)
                        {
                            return bitmap.Clone(new Rectangle(0, 0, size.Width, size.Height), PixelFormat.Format32bppArgb);
                        }
                        isOk = true;
                        return bitmap;
                    }
                    finally
                    {
                        if (!isOk) bitmap.Dispose();
                    }
                }
                finally
                {
                    countdownEvent.Signal();
                }
            }
            return null;
        }

        /// <summary>
        /// Work only when enable <see cref="ClientConfig.IsUseD3D11ForUiRender"/>
        /// </summary>
        /// <returns></returns>
        public ScrcpyUiView InitScrcpyUiView()
        {
            return new ScrcpyUiView(this);
        }

        /// <summary>
        /// Pushes the server jar, then runs it once in query mode to read back what the device supports.
        /// </summary>
        /// <param name="listSupportQuery">What to list, plus the
        /// <see cref="ListSupportQuery.DeployConfig"/> saying where adb is and which jar to run.</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        public async Task<ScrcpyServerListSupport> ListSupportAsync(
            ListSupportQuery listSupportQuery,
            CancellationToken cancellationToken = default)
        {
            if (listSupportQuery is null) throw new ArgumentNullException(nameof(listSupportQuery));

            ScrcpyDeployConfig deployConfig = listSupportQuery.DeployConfig;
            string scrcpyServerAndroidPath = deployConfig.GetResolvedAndroidPath();

            await AdbHelper.PushServerAsync(deployConfig, DeviceId, cancellationToken);

            string q = string.Join(" ", listSupportQuery.GetArguments().Where(x => !string.IsNullOrWhiteSpace(x)));
            var result = await AdbHelper.RunServerWithAdbAsync(
                deployConfig.AdbPath,
                DeviceId,
                $"shell CLASSPATH={scrcpyServerAndroidPath} app_process / com.genymobile.scrcpy.Server {q}",
                cancellationToken
                );

            if (!string.IsNullOrWhiteSpace(result.StdErr))
                throw new Exception(result.StdErr);

            return ScrcpyServerListSupport.Parse(result.StdOut);
        }

        /// <summary>
        /// Returns a read-only <see cref="ScrcpyAudioStream"/> that delivers decoded audio
        /// resampled to the specified format, sample rate, and channel count.
        /// </summary>
        /// <param name="format">Output sample format (default: <see cref="AVSampleFormat.S16"/>).</param>
        /// <param name="sampleRate">Output sample rate in Hz (default: 48000).</param>
        /// <param name="channels">Number of output channels (default: 2).</param>
        /// <exception cref="ArgumentException">Planar <paramref name="format"/> (output is a single interleaved buffer).</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="sampleRate"/> or <paramref name="channels"/> is not positive.</exception>
        public ScrcpyAudioStream GetAudioStream(
            AVSampleFormat format = AVSampleFormat.S16,
            int sampleRate = 48000,
            int channels = 2)
        {
            switch (format)
            {
                case AVSampleFormat.U8P:
                case AVSampleFormat.S16P:
                case AVSampleFormat.S32P:
                case AVSampleFormat.FLTP:
                case AVSampleFormat.DBLP:
                case AVSampleFormat.S64P:
                    throw new ArgumentException("Planar sample formats are not supported, use an interleaved format", nameof(format));
            }
            if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
            return new ScrcpyAudioStream(this, format, sampleRate, channels);
        }


        readonly NativeOnDisconnectDelegate NativeOnDisconnectDelegate;
        // Runs on the native thread that is ending, which Stop joins: must not block or call native.
        void onDisconnect(ScrcpyDisconnectSource source)
        {
            ScrcpySession? session = _session;
            if (session is not null && session.OnStreamEnded(source))
                EndSession(session, source);
        }

        private void EndSession(ScrcpySession session, ScrcpyDisconnectSource source)
        {
            ThreadPool.QueueUserWorkItem(o =>
            {
                lock (_sessionLock)
                {
                    // Otherwise it was stopped already and a newer session is running.
                    if (ReferenceEquals(_session, session))
                        Stop();
                }
                OnDisconnect?.Invoke(source);
            });
        }

        private void Control_OnClipboardReceived(IControl control, string data)
        {
            this.LastClipboard = data;
        }


        #region Function Control
        internal bool SendControl(byte[] command)
        {
            bool result = false;

            if (countdownEvent.TryAddCount())
            {
                result = NativeWrapper.ScrcpyControlCommand(_handle, command, command.Length);
                countdownEvent.Signal();
            }

            return result;
        }
        #endregion


        internal bool D3DImageViewRender(IntPtr d3dView, IntPtr surface, bool isNewSurface, ref bool isNewtargetView)
        {
            bool result = false;
            if (countdownEvent.SafeTryAddCount())//must safe because this is call from ui thread
            {
                result = NativeWrapper.D3DImageViewRender(d3dView, this._handle, surface, isNewSurface, ref isNewtargetView);
                countdownEvent.Signal();
            }
            return result;
        }

        /// <summary>
        /// Native ScrcpyReadAudioRaw guarded by <see cref="countdownEvent"/> so Dispose cannot free the
        /// native handle while a read (which may wait up to <paramref name="waitFrameTime"/> ms) is running.
        /// </summary>
        /// <returns>false if this instance is disposed/disposing; otherwise true and <paramref name="pts"/>
        /// holds the native result.</returns>
        internal bool TryReadAudioRaw(byte[] buffer, int outNbChannels, int outSampleRate, int outSampleFmt,
            long lastPts, uint waitFrameTime, out long pts, out int bytesWritten)
        {
            pts = -1;
            bytesWritten = 0;
            if (!countdownEvent.SafeTryAddCount())
                return false;
            try
            {
                pts = NativeWrapper.ScrcpyReadAudioRaw(_handle, buffer, buffer.Length, outNbChannels, outSampleRate,
                    outSampleFmt, lastPts, waitFrameTime, ref bytesWritten);
                return true;
            }
            finally
            {
                countdownEvent.Signal();
            }
        }

        internal bool IsNewFrame(ref long pts)
        {
            bool result = false;
            if (countdownEvent.SafeTryAddCount())//must safe because this is call from ui thread
            {
                result = NativeWrapper.ScrcpyIsNewFrame(this._handle, ref pts);
                countdownEvent.Signal();
            }
            return result;
        }

        Size GetScreenSize()
        {
            int w = 0;
            int h = 0;
            if (countdownEvent.TryAddCount())
            {
                NativeWrapper.ScrcpyGetScreenSize(_handle, ref w, ref h);
                countdownEvent.Signal();
            }
            if (w == -1 || h == -1)
                return PhysicalScreenSizeCache ?? Size.Empty;
            return new Size(w, h);
        }

        /// <summary>
        /// Force re-query screen size from ADB and update the cache.<br/>
        /// Only use this when <c>IsVideo = false</c> (control-only mode),
        /// for example after a screen rotation event.
        /// </summary>
        /// <param name="cancellationToken">Cancelling kills the adb process.</param>
        /// <returns>The updated screen size, or <see cref="Size.Empty"/> if the query failed.</returns>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled;
        /// the cached size is left unchanged.</exception>
        public async Task<Size> RefreshScreenSizeFromAdbAsync(CancellationToken cancellationToken = default)
        {
            Size? size = await QueryScreenSizeViaAdbAsync(cancellationToken).ConfigureAwait(false);
            PhysicalScreenSizeCache = size;
            return size ?? Size.Empty;
        }

        async Task<Size?> QueryScreenSizeViaAdbAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                using var p = new Process();
                p.StartInfo = new ProcessStartInfo(_adbPath, $"-s {DeviceId} shell wm size")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                p.Start();
                using var killOnCancel = AdbHelper.RegisterKill(p, cancellationToken);
                string output = await p.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Run(() => p.WaitForExit(5000), cancellationToken).ConfigureAwait(false);
                // Parse "Physical size: WxH" — last match wins (handles Override size)
                var matches = Regex.Matches(output, @"(\d+)x(\d+)");
                if (matches.Count > 0)
                {
                    var m = matches[matches.Count - 1];
                    return new Size(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
            return null;
        }



        readonly NativeUhdiOutputDelegate _uhdiOutputDelegate;
        void UhdiOutputCallback(UInt16 id, UInt16 size, IntPtr buff)
        {
            // UHID output is not exposed yet. buff is only valid during this call: copy it before
            // handing it to another thread.
        }

    }
}
