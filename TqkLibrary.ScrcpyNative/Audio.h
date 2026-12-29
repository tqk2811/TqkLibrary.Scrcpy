#ifndef _H_Audio_H_
#define _H_Audio_H_
// Returned by the read functions instead of a pts: no frame is left and none will come.
#define AUDIO_READ_ENDED -2

class Audio
{
public:
	/// <param name="newFrameEvent">manual-reset event owned by Scrcpy, set after each decoded frame</param>
	Audio(Scrcpy* scrcpy, SOCKET sock, const ScrcpyNativeConfig& nativeConfig, HANDLE newFrameEvent);
	~Audio();
	void Start();
	void Stop();
	bool Init();

	INT64 ReadAudioFrame(AVFrame* pFrame, INT64 last_pts);
	INT64 ReadAudioRaw(BYTE* buffer, INT32 bufferSize, INT32 outNbChannels, INT32 outSampleRate, AVSampleFormat outSampleFmt, INT64 last_pts, INT32* outBytesWritten);

private:
	ScrcpyNativeConfig _nativeConfig{};
	Scrcpy* _scrcpy;
	HANDLE _newFrameEvent{ NULL };//not owned

	// The thread has decoded its last frame.
	std::atomic<bool> _isEnded{ false };
	// The device sent STREAM_ID_DISABLED. Only used by the thread.
	bool _isDisabledByDevice = false;

	//need delete
	AudioDecoder* _audioDecoder{ nullptr };
	SocketWrapper* _audioSock{ nullptr };



	//thread object
	void threadStart();

	std::atomic<bool> _isStopMainLoop{ false };
	DWORD _threadId{ 0 };
	HANDLE _threadHandle{ NULL };
	static DWORD WINAPI MyThreadFunction(LPVOID lpParam);
};
#endif

