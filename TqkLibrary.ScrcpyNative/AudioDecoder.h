#ifndef _H_AudioDecoder_H_
#define _H_AudioDecoder_H_
class AudioDecoder
{
public:
	AudioDecoder(const AVCodec* codec, const ScrcpyNativeConfig& nativeConfig);
	~AudioDecoder();
	bool Init();

	DecodeResult Decode(const AVPacket* packet);
	INT64 ReadAudioFrame(AVFrame* pFrame, INT64 last_pts);
	INT64 ReadAudioRaw(BYTE* buffer, INT32 bufferSize, INT32 outNbChannels, INT32 outSampleRate, AVSampleFormat outSampleFmt, INT64 last_pts, INT32* outBytesWritten);
private:
	//const
	const AVCodec* _codec = nullptr;
	ScrcpyNativeConfig _nativeConfig{};
	std::mutex _mtx_frame;



	//need delete
	AVFrame* _decoding_frame = nullptr;
	// avcodec_receive_frame clears its frame even when it returns none, so receive into this one and
	// swap: _decoding_frame then keeps the last decoded frame for the readers.
	AVFrame* _scratch_frame = nullptr;
	AVCodecContext* _codec_ctx = nullptr;



};
#endif
