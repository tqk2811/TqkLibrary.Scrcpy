#include "pch.h"
#include "Scrcpy_pch.h"

#define CONTROL_MSG_MAX_SIZE (1 << 18)//256k
#define CONTROL_SEND_BUFFER_SIZE (1 << 20)//1M
// Only reached when a message is larger than the room left in the send buffer
#define CONTROL_SEND_TIMEOUT_MS 500
enum ScrcpyControlReceivedType : BYTE
{
	DEVICE_MSG_TYPE_CLIPBOARD = 0,
	DEVICE_MSG_TYPE_ACK_CLIPBOARD = 1,
	DEVICE_MSG_TYPE_UHID_OUTPUT = 2,
};
Control::Control(Scrcpy* scrcpy, SOCKET sock) {
	this->scrcpy = scrcpy;
	this->_sockControl = new SocketWrapper(sock);
	this->_sockControl->ChangeSendBufferSize(CONTROL_SEND_BUFFER_SIZE);
	this->_sockControl->ChangeSendTimeout(CONTROL_SEND_TIMEOUT_MS);
	this->_buffer = new BYTE[CONTROL_MSG_MAX_SIZE];
}

Control::~Control() {
	delete this->_sockControl;
	delete[] this->_buffer;
	if (this->_threadHandle != NULL)
		CloseHandle(this->_threadHandle);
}
void Control::Start() {
	this->_threadHandle =
		CreateThread(
			NULL,                   // default security attributes
			0,                      // use default stack size  
			MyThreadFunction,       // thread function name
			this,					// argument to thread function 
			0,                      // use default creation flags 
			&_threadId);
}
void Control::Stop() {
	this->_isStop = true;
	this->_sockControl->StopAndJoin(this->_threadHandle);

	// A sender that gets the mutex after this sees _isStop and leaves the socket alone.
	while (!this->_mtx_send.try_lock_for(std::chrono::milliseconds(SOCKET_CANCEL_RETRY_MS)))
		this->_sockControl->CancelPending();
	this->_mtx_send.unlock();
}
DWORD WINAPI Control::MyThreadFunction(LPVOID lpParam) {
	Control* control = (Control*)lpParam;
	control->threadStart();
	control->scrcpy->FireDisconnectCallback(ScrcpyDisconnectSource_Control);
	return 0;
}
bool Control::ControlCommand(const BYTE* command, const int sizeInByte) {
	std::lock_guard<std::timed_mutex> lock(this->_mtx_send);
	if (this->_isStop)
		return false;
	return this->_sockControl->TryWrite(command, sizeInByte);
}

void Control::threadStart() {
	this->_sockControl->ChangeBlockMode(true);
	this->_sockControl->ChangeBufferSize(CONTROL_MSG_MAX_SIZE);
	while (!this->_isStop) {

		int readSize = this->_sockControl->ReadAll(this->_buffer, 1);
		if (readSize != 1)
			return;

		ScrcpyControlReceivedType type = (ScrcpyControlReceivedType)this->_buffer[0];

		switch (type)
		{
		case DEVICE_MSG_TYPE_CLIPBOARD:
		{
			if (this->_sockControl->ReadAll(this->_buffer, 4) != 4)
				return;

			UINT32 len = sc_read32be(this->_buffer);
			if (len != 0)
			{
				// Release builds drop assert: an oversized length from a broken/malicious server
				// (or a desynced stream) would overflow _buffer, so disconnect instead.
				if (len > CONTROL_MSG_MAX_SIZE)
					return;

				if (this->_sockControl->ReadAll(this->_buffer, len) != len)
					return;
			}
			this->scrcpy->ControlClipboardCallback(this->_buffer, len);

			break;
		}
		case DEVICE_MSG_TYPE_ACK_CLIPBOARD:
		{
			if (this->_sockControl->ReadAll(this->_buffer, 8) != 8)
				return;
			UINT64 sequence = sc_read64be(this->_buffer);
			this->scrcpy->ControlClipboardAcknowledgementCallback(sequence);
			break;
		}

		case DEVICE_MSG_TYPE_UHID_OUTPUT:
		{
			if (this->_sockControl->ReadAll(this->_buffer, 4) != 4)
				return;
			// Format after the type byte: id (u16 BE), size (u16 BE), data[size]
			UINT16 id = sc_read16be(&_buffer[0]);
			UINT16 size = sc_read16be(&_buffer[2]);
			if (size != 0 && this->_sockControl->ReadAll(this->_buffer, size) != size)
				return;
			this->scrcpy->UhdiOutputCallback(id, size, this->_buffer);
			break;
		}
		default:
			break;
		}
	}
}