#ifndef _H_SocketWrapper_H_
#define _H_SocketWrapper_H_
#define PACKET_BUFFER_SIZE 1 << 18//256k
#define HEADER_SIZE 12
#define SOCKET_CANCEL_RETRY_MS 50
// Sent instead of a codec id (server: Streamer.writeDisableStream, client: app/src/demuxer.c).
#define STREAM_ID_DISABLED 0 // audio can't be captured, the session goes on without it
// 1 is a configuration error that must end the session. It is not a known codec id, so it takes
// the same path as an unsupported codec.
class SocketWrapper
{
public:
	SocketWrapper(SOCKET sock);
	~SocketWrapper();
	// Makes pending and later calls on the socket fail, whatever the peer does.
	void Stop();
	// Stop, then waits for the thread that reads this socket (may be NULL).
	void StopAndJoin(HANDLE thread);
	void CancelPending();
	int ReadAll(BYTE* buff, int length);
	// Queues the whole buffer in the socket send buffer, or returns false without sending anything
	// when that buffer is full. Callers must serialize calls.
	bool TryWrite(const BYTE* buff, int length);
	bool ChangeBlockMode(bool isBlock);
	bool ChangeBufferSize(int sizeInByte = PACKET_BUFFER_SIZE);
	bool ChangeSendBufferSize(int sizeInByte);
	bool ChangeSendTimeout(DWORD milliseconds);
	bool ReadPackage(AVPacket* packet);
	// Reads the 4 bytes that start a stream: a codec id, or one of STREAM_ID_*.
	// false if the connection ended before that.
	bool ReadCodecId(uint32_t& rawCodecId);
private:
	SOCKET _sock;
	// Recycles packet data buffers across ReadPackage calls so we don't malloc/free one per frame.
	// Owned by this wrapper (single read thread), torn down in the destructor.
	AVBufferPool* _packetBufferPool{ nullptr };
	int _packetBufferPoolSize{ 0 };
};
#endif // !SocketWrapper_H