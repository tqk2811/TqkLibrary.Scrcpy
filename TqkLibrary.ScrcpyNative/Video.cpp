#include "pch.h"
#include "Utils.h"
#include "Scrcpy_pch.h"
#define DEVICE_NAME_SIZE 64


Video::Video(Scrcpy* scrcpy, SOCKET sock, const ScrcpyNativeConfig& nativeConfig) {
	this->_scrcpy = scrcpy;
	this->_videoSock = new SocketWrapper(sock);
	this->_nativeConfig = nativeConfig;
	this->_deviceName = "";
}

Video::~Video() {
	if (this->_parsePacket)
		delete this->_parsePacket;
	if (this->_videoDecoder)
		delete this->_videoDecoder;
	if (this->_videoSock)
		delete this->_videoSock;
	if (this->_threadHandle != NULL)
		CloseHandle(this->_threadHandle);
	if (this->_mtx_waitFirstFrame != NULL)
		CloseHandle(this->_mtx_waitFirstFrame);
}

void Video::Start() {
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

void Video::Stop() {
	this->_isStopMainLoop = true;
	this->_videoSock->StopAndJoin(this->_threadHandle);
}

bool Video::Init() {
	//first bool is true for manual reset else auto reset, second bool is initially signaled
	this->_mtx_waitFirstFrame = CreateEvent(NULL, TRUE, FALSE, NULL);
	if (this->_mtx_waitFirstFrame == NULL)
		return false;

	return this->_videoSock->ChangeBlockMode(true);
}

DWORD WINAPI Video::MyThreadFunction(LPVOID lpParam) {
	Video* video = (Video*)lpParam;
	video->threadStart();
	video->_isStopped = true;
	video->_scrcpy->FireDisconnectCallback(ScrcpyDisconnectSource_Video);
	return 0;
}

bool Video::WaitForFirstFrame(DWORD timeout) {
	auto ret = WaitForSingleObject(this->_mtx_waitFirstFrame, timeout);
	return ret == WAIT_OBJECT_0;
}

void Video::threadStart() {
	this->_videoSock->ChangeBufferSize();

	// Device name is read in ScrcpyInstance::Start() before the thread starts

	uint32_t rawCodecId = 0;
	if (!this->_videoSock->ReadCodecId(rawCodecId))
		return;
	AVCodecID codecId = sc_demuxer_to_avcodec_id(rawCodecId);
	const AVCodec* codec_decoder = avcodec_find_decoder(codecId);
	if (!codec_decoder)
		return;

	bool must_merge_config_packet = codecId == AVCodecID::AV_CODEC_ID_H264
		|| codecId == AV_CODEC_ID_H265;


	// scrcpy v4.0 wire format, verified unchanged through v5.0.1 (ref app/src/demuxer.c):
	// After codec_id, the video stream begins with a 12-byte "session" header
	// (MSB of byte 0 set) carrying the initial width/height. It replaces the
	// old 8-byte width/height block. The decoder re-derives the frame size from
	// the bitstream, so these values are informational only here.
	BYTE session_buffer[HEADER_SIZE];
	if (this->_videoSock->ReadAll(session_buffer, HEADER_SIZE) != HEADER_SIZE)
		return;

	// First header must be a session header (MSB of byte 0 set).
	if (!(session_buffer[0] & 0x80))
		return;

	uint32_t width = sc_read32be(session_buffer + 4);
	uint32_t height = sc_read32be(session_buffer + 8);

	// The official client rejects a zero-sized session: the device failed to configure the capture,
	// so the stream that follows is unusable.
	if (!width || !height)
		return;

#if _DEBUG
	bool client_resized = (session_buffer[3] & 1) != 0;
	printf(std::string("width:").append(std::to_string(width)).append("\r\n").c_str());
	printf(std::string("height:").append(std::to_string(height)).append("\r\n").c_str());
	printf(std::string("client_resized:").append(std::to_string(client_resized)).append("\r\n").c_str());
#endif

	if (must_merge_config_packet)
	{
		this->_parsePacket = new ParsePacket(codec_decoder);
		if (!this->_parsePacket->Init())
			return;
	}

	this->_videoDecoder = new VideoDecoder(codec_decoder, this->_nativeConfig);
	if (!this->_videoDecoder->Init())
		return;

	AVPacket packet = {};
	while (!this->_isStopMainLoop)
	{
		if (!this->_videoSock->ReadPackage(&packet))
		{
			av_packet_unref(&packet);
			return;
		}

		if (must_merge_config_packet)
		{
			this->_parsePacket->ParserPushPacket(&packet);
		}

		bool is_config = packet.pts == AV_NOPTS_VALUE;
		if (!is_config)
		{
#if _DEBUG
			printf(std::string("Video pts:").append(std::to_string(packet.pts)).append("  ,len:").append(std::to_string(packet.size)).append("\r\n").c_str());
#endif

			DecodeResult decodeResult = this->_videoDecoder->Decode(&packet);
			if (decodeResult == DecodeResult::Error)
			{
				av_packet_unref(&packet);
				return;
			}
			if (decodeResult == DecodeResult::Frame && !this->_ishaveFrame)
			{
				SetEvent(this->_mtx_waitFirstFrame);
				this->_ishaveFrame = true;
			}
		}

		av_packet_unref(&packet);
	}
}

bool Video::GetScreenSize(int& w, int& h) {
	if (!_ishaveFrame)
		return false;

	return this->_videoDecoder->GetFrameSize(w, h);
}

bool Video::GetDeviceName(BYTE* buffer, int sizeInByte) {
	if (!_ishaveFrame)
		return false;

	auto name = this->_deviceName.c_str();
	memcpy(buffer, name, min(sizeInByte, this->_deviceName.size()));

	return true;
}

bool Video::GetCurrentRgbaFrame(AVFrame* frame) {
	if (!_ishaveFrame)
		return false;

	return this->_videoDecoder->Convert(frame);
}

bool Video::IsNewFrame(INT64& pts) {
	if (!this->_ishaveFrame || this->_videoDecoder == nullptr)
		return false;
	return this->_videoDecoder->IsNewFrame(pts);
}

bool Video::Draw(RenderTextureSurfaceClass* renderSurface, IUnknown* surface, bool isNewSurface, bool& isNewtargetView) {
	if (!this->_videoDecoder) return false;
	return this->_videoDecoder->Draw(
		renderSurface,
		surface,
		isNewSurface,
		isNewtargetView);
}