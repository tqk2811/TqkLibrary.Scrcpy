#ifndef _H_DecodeResult_H_
#define _H_DecodeResult_H_
enum class DecodeResult {
	Error,		//the stream can't go on
	NoFrame,	//packet accepted, but no frame is ready yet (reordering, packet without samples...)
	Frame,		//at least one new frame was published
};
#endif // !_H_DecodeResult_H_
