#ifndef _H_Control_H_
#define _H_Control_H_

class Control
{
public:
	Control(Scrcpy* scrcpy, SOCKET sock);
	~Control();
	void Start();
	// Returns once neither the read thread nor a ControlCommand call uses the socket anymore.
	void Stop();

	bool ControlCommand(const BYTE* command, const int sizeInByte);
private:
	//no need delete
	Scrcpy* scrcpy{ nullptr };

	//need delete
	SocketWrapper* _sockControl{ nullptr };
	BYTE* _buffer{ nullptr };
	
	//need close
	HANDLE _threadHandle{ NULL };

	
	DWORD _threadId{ 0 };
	void threadStart();
	std::atomic<bool> _isStop{ false };
	// Held while sending: keeps commands whole and lets Stop wait for the sender.
	std::timed_mutex _mtx_send;
	static DWORD WINAPI MyThreadFunction(LPVOID lpParam);
};

#endif // !Control_H

