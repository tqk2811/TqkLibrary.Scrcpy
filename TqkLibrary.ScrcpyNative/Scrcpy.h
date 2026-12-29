#ifndef _H_Scrcpy_H_
#define _H_Scrcpy_H_
class Scrcpy
{
public:
	Scrcpy();
	~Scrcpy();
	bool Connect(const ScrcpyNativeConfig& nativeConfig, SOCKET videoSock, SOCKET audioSock, SOCKET controlSock);
	void Stop();

	bool ControlCommand(const BYTE* command, const int sizeInByte);
	bool GetScreenShot(BYTE* buffer, const int sizeInByte, const int w, const int h, const int lineSize, const INT32 swsFlag);
	bool GetScreenSize(int& w, int& h);
	bool IsHaveScrcpyInstance();

	bool RegisterClipboardEvent(ClipboardReceivedDelegate callback);
	bool RegisterClipboardAcknowledgementEvent(ClipboardAcknowledgementDelegate clipboardAcknowledgementDelegate);
	bool RegisterDisconnectEvent(OnDisconnectDelegate onDisconnectDelegate);
	bool RegisterUhdiOutputEvent(UhdiOutputDelegate uhdiOutputDelegate);

	bool Draw(RenderTextureSurfaceClass* renderSurface, IUnknown* surface, bool isNewSurface, bool& isNewtargetView);
	bool IsNewFrame(INT64& pts);
	void FireDisconnectCallback(ScrcpyDisconnectSource source);
	void ControlClipboardCallback(BYTE* buffer, int length);
	void ControlClipboardAcknowledgementCallback(UINT64 sequence);
	void UhdiOutputCallback(UINT16 id, UINT16 size, const BYTE* buff);
	HANDLE GetAudioFrameEvent();

	INT64 ReadAudioFrame(AVFrame* pFrame, INT64 last_pts, DWORD waitFrameTime);
	INT64 ReadAudioRaw(BYTE* buffer, INT32 bufferSize, INT32 outNbChannels, INT32 outSampleRate, INT32 outSampleFmt, INT64 last_pts, DWORD waitFrameTime, INT32* outBytesWritten);
private:
	std::mutex _mutex;
	std::mutex _mutex_instance;
	// Owned here, not by Audio: readers wait on it after releasing _mutex, and Stop may delete
	// the instance during that wait. It lives until ~Scrcpy and is reused by every session.
	HANDLE _audioFrameEvent{ NULL };

	AVFrame cache{ 0 };
	ScrcpyInstance* _scrcpyInstance{ nullptr };
	ClipboardReceivedDelegate clipboardCallback{ nullptr };
	ClipboardAcknowledgementDelegate clipboardAcknowledgementCallback{ nullptr };
	UhdiOutputDelegate _uhdiOutputDelegate{ nullptr };
	OnDisconnectDelegate disconnectCallback{ nullptr };
};

#endif
