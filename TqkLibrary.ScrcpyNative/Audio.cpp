#include "pch.h"
#include "Scrcpy_pch.h"

Audio::Audio(Scrcpy* scrcpy, SOCKET sock, const ScrcpyNativeConfig& nativeConfig, HANDLE newFrameEvent) {
	this->_scrcpy = scrcpy;
	this->_audioSock = new SocketWrapper(sock);
	this->_nativeConfig = nativeConfig;
	this->_newFrameEvent = newFrameEvent;
}
Audio::~Audio() {
	if (this->_audioDecoder)
		delete this->_audioDecoder;
	delete this->_audioSock;
	if (this->_threadHandle != NULL)
		CloseHandle(this->_threadHandle);
}
void Audio::Start() {
	//
	this->_threadHandle =
		CreateThread(
			NULL,                   // default security attributes
			0,                      // use default stack size  
			MyThreadFunction,       // thread function name
			this,					// argument to thread function 
			0,                      // use default creation flags 
			&_threadId);
}
void Audio::Stop() {
	this->_isStopMainLoop = true;
	this->_audioSock->StopAndJoin(this->_threadHandle);
}
bool Audio::Init() {
	if (this->_newFrameEvent == NULL)
		return false;

	return this->_audioSock->ChangeBlockMode(true);
}
INT64 Audio::ReadAudioFrame(AVFrame* pFrame, INT64 last_pts)
{
	// Before reading: the last frame may be decoded in between.
	bool isEnded = this->_isEnded;
	INT64 result = -1;
	if (this->_audioDecoder != nullptr)
		result = this->_audioDecoder->ReadAudioFrame(pFrame, last_pts);
	return result < 0 && isEnded ? AUDIO_READ_ENDED : result;
}
INT64 Audio::ReadAudioRaw(BYTE* buffer, INT32 bufferSize, INT32 outNbChannels, INT32 outSampleRate, AVSampleFormat outSampleFmt, INT64 last_pts, INT32* outBytesWritten)
{
	bool isEnded = this->_isEnded;
	INT64 result = -1;
	if (this->_audioDecoder != nullptr)
		result = this->_audioDecoder->ReadAudioRaw(buffer, bufferSize, outNbChannels, outSampleRate, outSampleFmt, last_pts, outBytesWritten);
	return result < 0 && isEnded ? AUDIO_READ_ENDED : result;
}
DWORD Audio::MyThreadFunction(LPVOID lpParam) {
	Audio* audio = (Audio*)lpParam;
	audio->threadStart();
	audio->_isEnded = true;
	SetEvent(audio->_newFrameEvent);//a waiting reader has nothing left to wait for

	// Not a disconnect while another stream runs: that one reports the end of the session.
	if (audio->_isDisabledByDevice && (audio->_nativeConfig.IsVideo || audio->_nativeConfig.IsControl))
		return 0;
	audio->_scrcpy->FireDisconnectCallback(ScrcpyDisconnectSource_Audio);
	return 0;
}
void Audio::threadStart() {
	this->_audioSock->ChangeBufferSize();

	uint32_t rawCodecId = 0;
	if (!this->_audioSock->ReadCodecId(rawCodecId))
		return;
	if (rawCodecId == STREAM_ID_DISABLED)
	{
		this->_isDisabledByDevice = true;
		return;
	}

	const AVCodec* codec_decoder = avcodec_find_decoder(sc_demuxer_to_avcodec_id(rawCodecId));
	if (!codec_decoder)
		return;

	this->_audioDecoder = new AudioDecoder(codec_decoder, this->_nativeConfig);
	if (!this->_audioDecoder->Init())
		return;

	while (!this->_isStopMainLoop)
	{
		AVPacket packet = {};
		if (!this->_audioSock->ReadPackage(&packet))
		{
			av_packet_unref(&packet);
			return;
		}

		//https://github.com/Genymobile/scrcpy/blob/21df2c240e544b1c1eba7775e1474c1c772be04b/app/src/decoder.c#L40
		if (packet.pts != AV_NOPTS_VALUE)
		{
#if _DEBUG
			printf(std::string("Audio pts:").append(std::to_string(packet.pts)).append("  ,len:").append(std::to_string(packet.size)).append("\r\n").c_str());
#endif
			DecodeResult decodeResult = this->_audioDecoder->Decode(&packet);
			if (decodeResult == DecodeResult::Error)
			{
				av_packet_unref(&packet);
				return;
			}
			if (decodeResult == DecodeResult::Frame)
				SetEvent(this->_newFrameEvent);
		}
		av_packet_unref(&packet);
	}
}