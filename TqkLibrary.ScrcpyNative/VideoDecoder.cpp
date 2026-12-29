#include "pch.h"
#include "Scrcpy_pch.h"

#define DeleteHeap(v) if(v != nullptr) { delete v; v = nullptr; } 


VideoDecoder::VideoDecoder(const AVCodec* codec, const ScrcpyNativeConfig& nativeConfig) {
	this->_codec = codec;
	this->_nativeConfig = nativeConfig;
	this->_hwType = (AVHWDeviceType)nativeConfig.HwType;
}

VideoDecoder::~VideoDecoder() {
	avcodec_free_context(&_codec_ctx);
	if (this->_decoding_frame != NULL) av_frame_free(&_decoding_frame);
	if (this->_scratch_frame != NULL) av_frame_free(&_scratch_frame);
	DeleteHeap(this->m_vertex);
	DeleteHeap(this->m_d3d11_inputNv12);
	DeleteHeap(this->m_d3d11_pixel_Nv12ToRgba);
	DeleteHeap(this->m_d3d11_pixel_Nv12ToBgra);
	DeleteHeap(this->m_d3d11_renderTexture);
	DeleteHeap(this->m_d3d11);
}


bool VideoDecoder::Init() {
	this->_codec_ctx = avcodec_alloc_context3(this->_codec);
	if (this->_codec_ctx == NULL)
		return FALSE;

	// Force low delay: output each decoded frame immediately without reorder buffering.
	// scrcpy streams normally contain no B-frames, so this is safe and mirrors scrcpy's own decoder.
	// If an encoder reorders anyway, Decode reports NoFrame until the first frame is ready.
	this->_codec_ctx->flags |= AV_CODEC_FLAG_LOW_DELAY;

	this->_decoding_frame = av_frame_alloc();
	if (this->_decoding_frame == NULL)
		return FALSE;

	this->_scratch_frame = av_frame_alloc();
	if (this->_scratch_frame == NULL)
		return FALSE;

	if (this->_hwType != AVHWDeviceType::AV_HWDEVICE_TYPE_NONE)
	{
		if (!avcheck(av_hwdevice_ctx_create(
			&_codec_ctx->hw_device_ctx,
			this->_hwType,
			nullptr,
			nullptr,
			0)))
			return FALSE;

		// Zero-copy: route D3D11 frame-format negotiation through GetHwFormat so it can allocate a
		// shader-readable pool. Enabled automatically when the driver supports it — GetHwFormat ->
		// SetupHwFramesCtx gates on CheckFormatSupport and falls back to the copy path otherwise.
		// Must be set before avcodec_open2; get_format itself runs at the first decode.
		if (this->_hwType == AVHWDeviceType::AV_HWDEVICE_TYPE_D3D11VA)
		{
			this->_codec_ctx->opaque = this;
			this->_codec_ctx->get_format = &VideoDecoder::GetHwFormat;
		}
	}

	if (!avcheck(avcodec_open2(this->_codec_ctx, this->_codec, nullptr))) {
		return FALSE;
	}

	if (this->_nativeConfig.IsUseD3D11ForUiRender)
	{
		switch (this->_hwType)
		{
		case AVHWDeviceType::AV_HWDEVICE_TYPE_D3D11VA:
		{
			AVHWDeviceContext* hw_device_ctx = reinterpret_cast<AVHWDeviceContext*>(this->_codec_ctx->hw_device_ctx->data);
			AVD3D11VADeviceContext* d3d11va_device_ctx = reinterpret_cast<AVD3D11VADeviceContext*>(hw_device_ctx->hwctx);

			this->m_d3d11 = new D3DClass();
			if (!this->m_d3d11->Initialize(d3d11va_device_ctx))
				return false;

			this->m_vertex = new VertexShaderClass();
			if (!this->m_vertex->Initialize(this->m_d3d11->GetDevice()))
				return false;

			m_d3d11_inputNv12 = new InputTextureNv12Class();
			m_d3d11_pixel_Nv12ToRgba = new PixelShaderNv12ToImage32Class(Image32Format::RGBA);
			m_d3d11_pixel_Nv12ToBgra = new PixelShaderNv12ToImage32Class(Image32Format::BGRA);
			m_d3d11_renderTexture = new RenderTextureClass();

			break;
		}
		case AVHWDeviceType::AV_HWDEVICE_TYPE_NONE:
		{
			this->m_d3d11 = new D3DClass();
			if (!this->m_d3d11->Initialize())
				return false;

			this->m_vertex = new VertexShaderClass();
			if (!this->m_vertex->Initialize(this->m_d3d11->GetDevice()))
				return false;

			m_d3d11_inputNv12 = new InputTextureNv12Class();
			m_d3d11_pixel_Nv12ToRgba = new PixelShaderNv12ToImage32Class(Image32Format::RGBA);
			m_d3d11_pixel_Nv12ToBgra = new PixelShaderNv12ToImage32Class(Image32Format::BGRA);
			m_d3d11_renderTexture = new RenderTextureClass();
			break;
		}
		default:
			return FALSE;
		}
	}

	return TRUE;
}

enum AVPixelFormat VideoDecoder::GetHwFormat(AVCodecContext* ctx, const enum AVPixelFormat* pix_fmts) {
	VideoDecoder* self = reinterpret_cast<VideoDecoder*>(ctx->opaque);
	for (const enum AVPixelFormat* p = pix_fmts; *p != AV_PIX_FMT_NONE; ++p)
	{
		if (*p == AV_PIX_FMT_D3D11)
		{
			if (self != nullptr)
				self->SetupHwFramesCtx(ctx);
			return AV_PIX_FMT_D3D11;
		}
	}
	// D3D11 not offered: fall back to the decoder's first (software) format.
	return pix_fmts[0];
}

void VideoDecoder::SetupHwFramesCtx(AVCodecContext* ctx) {
	// Early gate: only request a shader-readable pool if the driver can actually sample NV12 in a
	// shader. CheckFormatSupport is cheap; av_hwframe_ctx_init and the per-slice SRV creation remain
	// the final authority, hence the copy-path fallback kept everywhere below.
	AVHWDeviceContext* hw_device_ctx = reinterpret_cast<AVHWDeviceContext*>(ctx->hw_device_ctx->data);
	AVD3D11VADeviceContext* d3d11va_device_ctx = reinterpret_cast<AVD3D11VADeviceContext*>(hw_device_ctx->hwctx);

	UINT nv12_support = 0;
	if (FAILED(d3d11va_device_ctx->device->CheckFormatSupport(DXGI_FORMAT_NV12, &nv12_support)) ||
		(nv12_support & D3D11_FORMAT_SUPPORT_SHADER_SAMPLE) == 0)
	{
#if _DEBUG
		printf("VideoDecoder: driver can't shader-sample NV12, zero-copy disabled\r\n");
#endif
		return;// leave ctx->hw_frames_ctx null -> default decode-only pool + copy path
	}

	AVBufferRef* frames_ref = nullptr;
	if (!avcheck(avcodec_get_hw_frames_parameters(ctx, ctx->hw_device_ctx, AV_PIX_FMT_D3D11, &frames_ref)) ||
		frames_ref == nullptr)
		return;// leave ctx->hw_frames_ctx null: the decoder allocates its default decode-only pool

	AVHWFramesContext* frames_ctx = reinterpret_cast<AVHWFramesContext*>(frames_ref->data);
	AVD3D11VAFramesContext* d3d11_frames = reinterpret_cast<AVD3D11VAFramesContext*>(frames_ctx->hwctx);

	// Keep the decoder binding and add shader-resource so the renderer can create SRVs on the pool
	// textures. Give the pool a little headroom: the scratch-frame swap (see Decode) keeps two
	// frames referenced at once, on top of what the decoder itself needs.
	d3d11_frames->BindFlags |= D3D11_BIND_DECODER | D3D11_BIND_SHADER_RESOURCE;
	if (frames_ctx->initial_pool_size > 0)
		frames_ctx->initial_pool_size += 2;

	if (avcheck(av_hwframe_ctx_init(frames_ref)))
	{
		ctx->hw_frames_ctx = frames_ref;// decoder takes ownership of the ref
		this->_isHwShaderResourcePool = true;
#if _DEBUG
		printf("VideoDecoder: zero-copy D3D11 pool (SHADER_RESOURCE) ready\r\n");
#endif
	}
	else
	{
		// Driver refused the combined bind flags: drop our pool so the decoder falls back to its
		// default one and the existing copy path keeps working.
		av_buffer_unref(&frames_ref);
	}
}

DecodeResult VideoDecoder::Decode(const AVPacket* packet) {
	if (packet == nullptr)
		return DecodeResult::Error;

	DecodeResult result = DecodeResult::Error;

#if _DEBUG
	auto start(std::chrono::high_resolution_clock::now());
#endif
	if (avcheck(avcodec_send_packet(_codec_ctx, packet)))
	{
		result = DecodeResult::NoFrame;

		// Take every frame that is ready: one packet can release none or several, and frames left in
		// the decoder would eventually make avcodec_send_packet refuse the next packet.
		while (true)
		{
			// Decode into a scratch frame OUTSIDE the lock. avcodec_receive_frame is the expensive step
			// (software YUV decode on the CPU / HW surface retrieval) and only ever runs on this single
			// decode thread, so _codec_ctx needs no lock. Keeping it out of _mtx_frame means the render
			// thread (Draw/IsNewFrame) no longer stalls while a frame is being decoded.
			int err = avcodec_receive_frame(_codec_ctx, _scratch_frame);
			if (err == AVERROR(EAGAIN))
				break;

			if (!avcheck(err) || !this->PublishScratchFrame())
			{
				result = DecodeResult::Error;
				break;
			}
			result = DecodeResult::Frame;
		}
	}
#if _DEBUG
	auto finish(std::chrono::high_resolution_clock::now());
	auto r = std::chrono::duration_cast<std::chrono::microseconds>(finish - start);
	std::wstring text(L"VideoDecoder: ");
	text.append(std::to_wstring(r.count()));
	text.append(L"us");
	text.append(L"\r");
	OutputDebugString(text.c_str());
#endif

	return result;
}

bool VideoDecoder::PublishScratchFrame() {
	bool result = true;

	_mtx_frame.lock();
	// Publish the freshly decoded frame with a cheap pointer swap, then upload it to the NV12
	// texture. Both stay inside the lock because they touch state shared with the render thread:
	// _decoding_frame, and the m_d3d11_inputNv12 texture drawn via the same D3D11 device context
	// (SINGLETHREADED on the software path, so Copy and Draw must not run concurrently).
	AVFrame* tmp = _decoding_frame;
	_decoding_frame = _scratch_frame;
	_scratch_frame = tmp;

	if (_nativeConfig.IsUseD3D11ForUiRender &&
		((_decoding_frame->format == AV_PIX_FMT_D3D11 && _decoding_frame->hw_frames_ctx != nullptr) ||
			_decoding_frame->format == AV_PIX_FMT_YUV420P))//on AV_PIX_FMT_D3D11 false or AV_HWDEVICE_TYPE_NONE
	{
		// Without its textures the renderer has nothing valid to draw, so a failure ends the stream.
		result = this->m_d3d11_inputNv12->Initialize(this->m_d3d11->GetDevice(), _decoding_frame->width, _decoding_frame->height) &&
			this->m_d3d11_inputNv12->Copy(this->m_d3d11->GetDevice(), this->m_d3d11->GetDeviceContext(), _decoding_frame, this->_isHwShaderResourcePool);
	}
	_mtx_frame.unlock();

	return result;
}

bool VideoDecoder::Convert(AVFrame* frame) {
	bool result = false;

	_mtx_frame.lock();

	if (_decoding_frame->hw_frames_ctx == nullptr)//HW failed
	{
		if (_decoding_frame->format == AVPixelFormat::AV_PIX_FMT_YUV420P && _nativeConfig.IsUseD3D11ForUiRender)// -> m_d3d11_inputYv12
		{
			if (_nativeConfig.IsUseD3D11ForConvert)
			{
				result = Nv12Convert(frame);
			}
			else
			{
				result = this->TransferNoHw(frame);
			}
		}
		else//other hw
		{
			result = this->TransferNoHw(frame);
		}
	}
	else//HW success
	{
		switch (this->_hwType)
		{
		case AVHWDeviceType::AV_HWDEVICE_TYPE_D3D11VA:
		{
			// The shader pipeline only exists when IsUseD3D11ForUiRender is set, see Init.
			result = _nativeConfig.IsUseD3D11ForUiRender ? Nv12Convert(frame) : this->FFmpegTransfer(frame);
			break;
		}
		case AVHWDeviceType::AV_HWDEVICE_TYPE_CUDA://nvidia 
		case AVHWDeviceType::AV_HWDEVICE_TYPE_DXVA2://DirectX Video Acceleration by microsoft
		case AVHWDeviceType::AV_HWDEVICE_TYPE_VDPAU://nvidia api
		case AVHWDeviceType::AV_HWDEVICE_TYPE_VAAPI://by intel
		case AVHWDeviceType::AV_HWDEVICE_TYPE_OPENCL://by amd
		case AVHWDeviceType::AV_HWDEVICE_TYPE_VULKAN://gpu
		{
			result = this->FFmpegTransfer(frame);
			break;
		}
		//case AVHWDeviceType::AV_HWDEVICE_TYPE_DRM://Digital rights management video
		//case AVHWDeviceType::AV_HWDEVICE_TYPE_MEDIACODEC://android
		//case AVHWDeviceType::AV_HWDEVICE_TYPE_VIDEOTOOLBOX://apple api

		case AVHWDeviceType::AV_HWDEVICE_TYPE_NONE://cpu
		case AVHWDeviceType::AV_HWDEVICE_TYPE_QSV://cpu
		default:
		{
			result = this->TransferNoHw(frame);
			break;
		}
		}
	}

	_mtx_frame.unlock();
	return result;
}

bool VideoDecoder::Nv12Convert(AVFrame* frame) {
	ComPtr<ID3D11DeviceContext> device_ctx = this->m_d3d11->GetDeviceContext();
	ComPtr<ID3D11Device> device = this->m_d3d11->GetDevice();

	if (this->m_d3d11_renderTexture->Initialize(device.Get(), this->m_d3d11_inputNv12->Width(), this->m_d3d11_inputNv12->Height()) &&
		this->m_d3d11_pixel_Nv12ToRgba->Initialize(device.Get(), this->_nativeConfig.Filter))
	{
		device_ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);

		this->m_vertex->Set(device_ctx.Get());

		if (this->m_d3d11_inputNv12->IsPlanar())
		{
			this->m_d3d11_pixel_Nv12ToRgba->Set(
				device_ctx.Get(),
				this->m_d3d11_inputNv12->Get_Y_View(),
				this->m_d3d11_inputNv12->Get_U_View(),
				this->m_d3d11_inputNv12->Get_V_View()
			);
		}
		else
		{
			this->m_d3d11_pixel_Nv12ToRgba->Set(
				device_ctx.Get(),
				this->m_d3d11_inputNv12->Get_Y_View(),
				this->m_d3d11_inputNv12->Get_UV_View()
			);
		}

		this->m_d3d11_renderTexture->SetRenderTarget(device_ctx.Get(), nullptr);
		this->m_d3d11_renderTexture->SetViewPort(device_ctx.Get(), this->m_d3d11_inputNv12->Width(), this->m_d3d11_inputNv12->Height());

		/*static FLOAT blendFactor[4] = { 0.f, 0.f, 0.f, 0.f };
		device_ctx->OMSetBlendState(nullptr, blendFactor, 0xffffffff);*/

		this->m_d3d11_renderTexture->ClearRenderTarget(device_ctx.Get(), nullptr, 0, 0, 0, 0);
		device_ctx->Draw(this->m_vertex->GetVertexCount(), 0);

		device_ctx->Flush();
		return this->m_d3d11_renderTexture->GetImage(device_ctx.Get(), _decoding_frame, frame);
	}
	return false;
}

bool VideoDecoder::IsNewFrame(INT64& pts) {
	_mtx_frame.lock();

	bool result = _decoding_frame->pts > pts;
	if (result) pts = _decoding_frame->pts;

	_mtx_frame.unlock();

	return result;
}

bool VideoDecoder::GetFrameSize(int& w, int& h) {
	if (_decoding_frame == nullptr)
		return false;

	_mtx_frame.lock();

	w = _decoding_frame->width;
	h = _decoding_frame->height;

	_mtx_frame.unlock();

	return true;
}

bool VideoDecoder::TransferNoHw(AVFrame* frame) {
	av_frame_ref(frame, _decoding_frame);
	return true;
}

bool VideoDecoder::FFmpegTransfer(AVFrame* frame) {
	av_frame_unref(frame);
	bool result = avcheck(av_hwframe_transfer_data(frame, _decoding_frame, 0));
	return result;
}

bool VideoDecoder::Draw(RenderTextureSurfaceClass* renderSurface, IUnknown* surface, bool isNewSurface, bool& isNewtargetView) {
	assert(renderSurface != nullptr);

	bool result = false;

	if (this->_nativeConfig.IsUseD3D11ForUiRender)
	{
#if _DEBUG
		auto start(std::chrono::high_resolution_clock::now());
#endif
		_mtx_frame.lock();

		ComPtr<ID3D11DeviceContext> device_ctx = this->m_d3d11->GetDeviceContext();
		ComPtr<ID3D11Device> device = this->m_d3d11->GetDevice();

		if (renderSurface->Initialize(device.Get(), surface, isNewSurface, isNewtargetView) &&
			this->m_d3d11_pixel_Nv12ToBgra->Initialize(device.Get(), this->_nativeConfig.Filter) &&
			this->m_vertex->Initialize(device.Get()))
		{
			bool isNewFrame = renderSurface->IsNewFrame(_decoding_frame);

			if (isNewFrame || isNewSurface)
			{
				device_ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);

				this->m_vertex->Set(device_ctx.Get());

				if (this->m_d3d11_inputNv12->IsPlanar())
				{
					this->m_d3d11_pixel_Nv12ToBgra->Set(
						device_ctx.Get(),
						this->m_d3d11_inputNv12->Get_Y_View(),
						this->m_d3d11_inputNv12->Get_U_View(),
						this->m_d3d11_inputNv12->Get_V_View()
					);
				}
				else
				{
					this->m_d3d11_pixel_Nv12ToBgra->Set(
						device_ctx.Get(),
						this->m_d3d11_inputNv12->Get_Y_View(),
						this->m_d3d11_inputNv12->Get_UV_View()
					);
				}

				renderSurface->SetRenderTarget(device_ctx.Get(), nullptr);
				renderSurface->SetViewPort(device_ctx.Get(), renderSurface->Width(), renderSurface->Height());

				device_ctx->Draw(this->m_vertex->GetVertexCount(), 0);

				// Flush so our draw is submitted before the WPF surface queue picks up the surface: we
				// render with a DIFFERENT D3D11 device (FFmpeg's hwaccel / the software device) than the
				// queue's producer, so without a flush an isolated present (e.g. resizing the window
				// while the device is idle) can show black. IsForceUiGpuFlush defaults to true.
				if (this->_nativeConfig.IsForceUiGpuFlush)
					device_ctx->Flush();
			}
			result = true;
		}
		_mtx_frame.unlock();

#if _DEBUG
		//auto finish(std::chrono::high_resolution_clock::now());
		//auto r = std::chrono::duration_cast<std::chrono::microseconds>(finish - start);
		//std::wstring text(L"Draw surface: ");
		//text.append(std::to_wstring(r.count()));
		//text.append(L"us");
		//text.append(L"\r");
		//OutputDebugString(text.c_str());
#endif
	}

	return result;
}