#ifndef _H_VideoDecoder_H_
#define _H_VideoDecoder_H_
class VideoDecoder
{
public:
	VideoDecoder(const AVCodec* codec, const ScrcpyNativeConfig& nativeConfig);
	~VideoDecoder();
	bool Init();

	DecodeResult Decode(const AVPacket* packet);

	bool Convert(AVFrame* frame);
	bool GetFrameSize(int& w, int& h);
	bool IsNewFrame(INT64& pts);
	bool Draw(RenderTextureSurfaceClass* renderSurface, IUnknown* surface, bool isNewSurface, bool& isNewtargetView);

private:
	bool TransferNoHw(AVFrame* frame);
	bool FFmpegTransfer(AVFrame* frame);
	bool Nv12Convert(AVFrame* frame);
	// Makes _scratch_frame the current frame and uploads it for the renderer.
	bool PublishScratchFrame();

	// get_format callback: when the decoder offers D3D11, request a shader-readable frames pool so
	// the renderer can sample decoded textures directly (zero-copy). Static to match the C callback
	// signature; reaches this instance through AVCodecContext::opaque.
	static enum AVPixelFormat GetHwFormat(AVCodecContext* ctx, const enum AVPixelFormat* pix_fmts);
	void SetupHwFramesCtx(AVCodecContext* ctx);
	// True once a D3D11 pool with D3D11_BIND_SHADER_RESOURCE was created (zero-copy available).
	bool _isHwShaderResourcePool{ false };

	ScrcpyNativeConfig _nativeConfig{};
	AVFrame* _decoding_frame{ nullptr };
	// Scratch frame the decode thread receives into OUTSIDE _mtx_frame, then swaps with
	// _decoding_frame under the lock. Lets avcodec_receive_frame run without blocking the render thread.
	AVFrame* _scratch_frame{ nullptr };
	AVCodecContext* _codec_ctx{ nullptr };
	const AVCodec* _codec{ nullptr };
	AVHWDeviceType _hwType{ AV_HWDEVICE_TYPE_NONE };





	D3DClass* m_d3d11{ nullptr };
	VertexShaderClass* m_vertex{ nullptr };

	InputTextureNv12Class* m_d3d11_inputNv12{ nullptr };

	PixelShaderNv12ToImage32Class* m_d3d11_pixel_Nv12ToRgba{ nullptr };//get screen shot

	PixelShaderNv12ToImage32Class* m_d3d11_pixel_Nv12ToBgra{ nullptr };//video render

	RenderTextureClass* m_d3d11_renderTexture{ nullptr };

	std::mutex _mtx_frame;
};
#endif // !MediaDecoder_H