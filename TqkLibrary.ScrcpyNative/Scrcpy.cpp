#include "pch.h"
#include "Scrcpy_pch.h"

Scrcpy::Scrcpy() {
	// On failure (NULL) Audio::Init refuses to start, so a session with audio fails to connect.
	this->_audioFrameEvent = CreateEvent(NULL, TRUE, FALSE, NULL);
}

Scrcpy::~Scrcpy() {
	Stop();//joins the audio thread, the last user of the event
	if (this->_audioFrameEvent != NULL)
		CloseHandle(this->_audioFrameEvent);
}

bool Scrcpy::Connect(const ScrcpyNativeConfig& nativeConfig, SOCKET videoSock, SOCKET audioSock, SOCKET controlSock) {
	_mutex_instance.lock();
	_mutex.lock();
	bool result = false;
	if (this->_scrcpyInstance == nullptr) {
		_mutex.unlock();

		auto instance = new ScrcpyInstance(this, nativeConfig);
		if (instance->Connect(videoSock, audioSock, controlSock)) {
			_mutex.lock();
			this->_scrcpyInstance = instance;
			_mutex.unlock();
			result = true;
		}
		else {
			delete instance;
		}
	}
	else _mutex.unlock();
	_mutex_instance.unlock();
	return result;
}

void Scrcpy::Stop() {
	_mutex.lock();

	if (this->_scrcpyInstance != nullptr) {
		delete this->_scrcpyInstance;
		this->_scrcpyInstance = nullptr;
	}

	av_frame_unref(&this->cache);

	_mutex.unlock();
}

bool Scrcpy::ControlCommand(const BYTE* command, const int sizeInByte) {
	// Sending blocks while the device does not read. Never do that under _mutex: Stop needs it to
	// get to the socket and cancel the send.
	std::shared_ptr<Control> control;

	_mutex.lock();
	if (this->_scrcpyInstance != nullptr)
		control = this->_scrcpyInstance->_control;
	_mutex.unlock();

	return control != nullptr && control->ControlCommand(command, sizeInByte);
}

bool Scrcpy::GetScreenShot(BYTE* buffer, const int sizeInByte, const int w, const int h, const int lineSize, const INT32 swsFlag) {
	//init class convert img here
	//copy lock and ref frame then unlock (for mini time lock)
	//convert frame

	AVFrame temp{ 0 };

	_mutex.lock();

	bool result = false;
	if (this->_scrcpyInstance != nullptr &&
		this->_scrcpyInstance->_video != nullptr) {
		if (this->_scrcpyInstance->_video->IsNewFrame(this->cache.pts))
		{
			av_frame_unref(&this->cache);
			result = this->_scrcpyInstance->_video->GetCurrentRgbaFrame(&this->cache);
		}
		else
			result = true;
	}
	if (result) av_frame_ref(&temp, &this->cache);

	_mutex.unlock();

	if (result) {
		result = FrameConventer::Convert(&temp, buffer, sizeInByte, w, h, lineSize, swsFlag);
	}
	av_frame_unref(&temp);
	return result;
}

bool Scrcpy::GetScreenSize(int& w, int& h) {
	_mutex.lock();

	bool result = false;
	if (this->_scrcpyInstance != nullptr) {
		if (this->_scrcpyInstance->_video != nullptr) {
			result = this->_scrcpyInstance->_video->GetScreenSize(w, h);
		}
		if (!result) {
			// No video: return stored physical size (-1 if not set, C# will query via ADB)
			w = this->_scrcpyInstance->_physicalScreenW;
			h = this->_scrcpyInstance->_physicalScreenH;
			result = true;
		}
	}

	_mutex.unlock();
	return result;
}


bool Scrcpy::IsHaveScrcpyInstance() {
	_mutex.lock();

	bool result = this->_scrcpyInstance != nullptr;

	_mutex.unlock();
	return result;
}

bool Scrcpy::Draw(RenderTextureSurfaceClass* renderSurface, IUnknown* surface, bool isNewSurface, bool& isNewtargetView) {
	assert(renderSurface != nullptr);

	_mutex.lock();

	bool result = false;
	if (this->_scrcpyInstance == nullptr)
	{
		renderSurface->Shutdown();
	}
	else if (this->_scrcpyInstance != nullptr &&
		this->_scrcpyInstance->_video != nullptr) {
		result = this->_scrcpyInstance->_video->Draw(
			renderSurface,
			surface,
			isNewSurface,
			isNewtargetView);
	}
	_mutex.unlock();
	return result;
}

bool Scrcpy::IsNewFrame(INT64& pts) {
	_mutex.lock();

	bool result = false;
	if (this->_scrcpyInstance != nullptr &&
		this->_scrcpyInstance->_video != nullptr) {
		result = this->_scrcpyInstance->_video->IsNewFrame(pts);
	}

	_mutex.unlock();
	return result;
}

bool Scrcpy::RegisterClipboardEvent(const ClipboardReceivedDelegate callback) {
	this->clipboardCallback = callback;
	return true;
}

bool Scrcpy::RegisterClipboardAcknowledgementEvent(ClipboardAcknowledgementDelegate callback) {
	this->clipboardAcknowledgementCallback = callback;
	return true;
}

bool Scrcpy::RegisterDisconnectEvent(OnDisconnectDelegate onDisconnectDelegate) {
	this->disconnectCallback = onDisconnectDelegate;
	return true;
}
bool Scrcpy::RegisterUhdiOutputEvent(UhdiOutputDelegate uhdiOutputDelegate) {
	this->_uhdiOutputDelegate = uhdiOutputDelegate;
	return true;
}
void Scrcpy::FireDisconnectCallback(ScrcpyDisconnectSource source) {
	if (this->disconnectCallback) this->disconnectCallback(source);
}

void Scrcpy::ControlClipboardCallback(BYTE* buffer, int length) {
	if (this->clipboardCallback) this->clipboardCallback(buffer, length);
}
void Scrcpy::ControlClipboardAcknowledgementCallback(UINT64 sequence) {
	if (this->clipboardAcknowledgementCallback) this->clipboardAcknowledgementCallback(sequence);
}
void Scrcpy::UhdiOutputCallback(UINT16 id, UINT16 size, const BYTE* buff) {
	if (this->_uhdiOutputDelegate) this->_uhdiOutputDelegate(id, size, buff);
}

HANDLE Scrcpy::GetAudioFrameEvent() {
	return this->_audioFrameEvent;
}

INT64 Scrcpy::ReadAudioRaw(BYTE* buffer, INT32 bufferSize, INT32 outNbChannels, INT32 outSampleRate, INT32 outSampleFmt, INT64 last_pts, DWORD waitFrameTime, INT32* outBytesWritten)
{
	INT64 result = -1;
	HANDLE waitHandle = NULL;

	_mutex.lock();
	if (this->_scrcpyInstance != nullptr &&
		this->_scrcpyInstance->_audio != nullptr)
	{
		waitHandle = this->_audioFrameEvent;
		ResetEvent(waitHandle);
		result = this->_scrcpyInstance->_audio->ReadAudioRaw(buffer, bufferSize, outNbChannels, outSampleRate, (AVSampleFormat)outSampleFmt, last_pts, outBytesWritten);
	}
	else if (this->_scrcpyInstance != nullptr)
		result = AUDIO_READ_ENDED;//session without audio
	_mutex.unlock();

	if (result < 0 && result != AUDIO_READ_ENDED && waitFrameTime > 0 && waitHandle != NULL)
	{
		auto ret = WaitForSingleObject(waitHandle, waitFrameTime);
		if (ret == WAIT_OBJECT_0)
		{
			_mutex.lock();
			if (this->_scrcpyInstance != nullptr &&
				this->_scrcpyInstance->_audio != nullptr)
			{
				result = this->_scrcpyInstance->_audio->ReadAudioRaw(buffer, bufferSize, outNbChannels, outSampleRate, (AVSampleFormat)outSampleFmt, last_pts, outBytesWritten);
			}
			_mutex.unlock();
		}
	}

	return result;
}

INT64 Scrcpy::ReadAudioFrame(AVFrame* pFrame, INT64 last_pts, DWORD waitFrameTime)
{
	INT64 result = -1;
	HANDLE waitHandle = NULL;

	_mutex.lock();
	if (this->_scrcpyInstance != nullptr &&
		this->_scrcpyInstance->_audio != nullptr
		)
	{
		waitHandle = this->_audioFrameEvent;
		ResetEvent(waitHandle);
		result = this->_scrcpyInstance->_audio->ReadAudioFrame(pFrame, last_pts);
	}
	else if (this->_scrcpyInstance != nullptr)
		result = AUDIO_READ_ENDED;//session without audio
	_mutex.unlock();


	if (result < 0 && result != AUDIO_READ_ENDED && waitFrameTime > 0 && waitHandle != NULL)
	{
		auto ret = WaitForSingleObject(waitHandle, waitFrameTime);
		if (ret == WAIT_OBJECT_0)
		{
			_mutex.lock();
			if (this->_scrcpyInstance != nullptr &&
				this->_scrcpyInstance->_audio != nullptr
				)
			{
				result = this->_scrcpyInstance->_audio->ReadAudioFrame(pFrame, last_pts);
			}
			_mutex.unlock();
		}
	}

	return result;
}