# Backlog

### [Cao] Gói clipboard từ thiết bị dài hơn 256 KiB ghi tràn heap

- Vấn đề: `Control::threadStart` đọc `len` từ socket rồi `ReadAll(_buffer, len)` vào buffer cố định `CONTROL_MSG_MAX_SIZE`; chặn duy nhất là `assert`, bản Release bỏ assert.
- Vị trí: `TqkLibrary.ScrcpyNative/Control.cpp:66-77`
- Vì sao: server lỗi/độc hoặc lệch luồng đọc (xem mục UHID) cho ra `len` bất kỳ là ghi đè heap. Sửa: `len > CONTROL_MSG_MAX_SIZE` thì return (ngắt kết nối) thay cho assert.
- Ngày ghi: 2026-11-30

### [Cao] Đọc sai gói `DEVICE_MSG_TYPE_UHID_OUTPUT`, lệch luồng control

- Vấn đề: Đọc 4 byte vào `_buffer[0..3]` nhưng lấy `id` từ `_buffer[1..2]`, `size` từ `_buffer[3..4]` (byte 4 là rác cũ) và không đọc `size` byte payload; callback nhận con trỏ `&_buffer[5]` chứa dữ liệu cũ.
- Vị trí: `TqkLibrary.ScrcpyNative/Control.cpp:90-98`
- Vì sao: đúng định dạng là `id(2 BE) size(2 BE) data(size)`; payload còn trong socket bị hiểu là type của gói sau, làm hỏng mọi gói clipboard tiếp theo và có thể dẫn tới tràn buffer ở mục trên. Sửa: `id=read16be(_buffer)`, `size=read16be(_buffer+2)`, rồi `ReadAll(_buffer, size)`.
- Ngày ghi: 2026-11-30

### [Cao] `ReadAudioRaw` với định dạng planar ghi ra vùng nhớ rác

- Vấn đề: `swr_convert(swr, &out_ptr, ...)` chỉ truyền một con trỏ đầu ra, nhưng `AVSampleFormat` public cho chọn `S16P/FLTP/...`; với định dạng planar và >1 kênh, swr đọc `out[1..]` từ stack rác rồi ghi vào đó.
- Vị trí: `TqkLibrary.ScrcpyNative/AudioDecoder.cpp:98-102`, `TqkLibrary.Scrcpy/Scrcpy.cs:533`
- Vì sao: ghi nhớ ngoài vùng, crash/hỏng heap. Sửa: từ chối định dạng planar ở `GetAudioStream` (`av_sample_fmt_is_planar`) hoặc cấp đủ mảng con trỏ theo kênh.
- Ngày ghi: 2026-11-30

### [Vừa] `Scrcpy.Connect` có thể chặn vô thời hạn ở bước accept

- Vấn đề: `listener.Server.ReceiveTimeout` không áp dụng cho `AcceptSocket`, nên `ConnectionTimeout` không có tác dụng ở bước này. Server trên thiết bị không gọi lại (lỗi `app_process`, không đọc được file jar) thì `Connect` chặn mãi, và `Dispose` chờ nó bằng `countdownEvent.Wait()` nên treo luôn thread gọi.
- Vị trí: `TqkLibrary.Scrcpy/Scrcpy.cs:238`, `TqkLibrary.Scrcpy/Scrcpy.cs:243`.
- Vì sao nên làm: app dùng thư viện không có cách nào huỷ một lần connect bị kẹt, đóng cửa sổ cũng bị treo. Cách sửa là accept có timeout thật, vd `Socket.Poll` hoặc `AcceptAsync` kèm token.
- Ngày ghi: 2026-11-09.

### [Vừa] `Connect` không bao giờ đóng `TcpListener`

- Vấn đề: `listener` tạo ở bước connect không được `Stop()` ở bất kỳ nhánh nào (thành công, `reverse`/`push` lỗi, accept lỗi, đọc tên thiết bị lỗi, native connect lỗi). Mỗi lần connect để lại một socket đang listen trên loopback tới khi GC dọn.
- Vị trí: `TqkLibrary.Scrcpy/Scrcpy.cs:220`, các nhánh `return` ở `TqkLibrary.Scrcpy/Scrcpy.cs:227`, `:229`, `:235`, `:252`, `:274`, `:294`.
- Vì sao nên làm: app reconnect nhiều lần thì rò socket/port; bọc `try/finally { listener.Stop(); }` là đủ.
- Ngày ghi: 2026-11-30.

### [Vừa] Gọi `Connect` khi đang kết nối làm rò process server và socket cũ

- Vấn đề: `ConnectInternal` gán đè `_serverProcess` và `_activeSockets` mà không `Stop()` phiên cũ, nên process `adb shell app_process` và 3 socket cũ không bao giờ bị kill/đóng.
- Vị trí: `TqkLibrary.Scrcpy/Scrcpy.cs:167`, `TqkLibrary.Scrcpy/Scrcpy.cs:284-286`.
- Vì sao nên làm: chặn (`IsConnected` thì throw/return false) hoặc tự `Stop()` trước khi connect lại.
- Ngày ghi: 2026-11-30.

### [Vừa] `GetScreenShot` bỏ qua kết quả native, trả bitmap trắng khi lỗi

- Vấn đề: giá trị `bool` của `NativeWrapper.ScrcpyGetScreenShot` bị bỏ qua; native từ chối (sai `lineSize`, chưa có frame) thì vẫn trả về một `Bitmap` trống thay vì `null`. Ngoài ra nếu có exception giữa `LockBits` và `UnlockBits` thì `bitmap` bị rò (không có `try/finally`).
- Vị trí: `TqkLibrary.Scrcpy/Scrcpy.cs:390-415`.
- Vì sao nên làm: người dùng không phân biệt được ảnh thật với ảnh lỗi (vd dò ảnh bị sai âm thầm).
- Ngày ghi: 2026-11-30.

### [Vừa] Các lệnh adb đồng bộ chờ không giới hạn

- Vấn đề: `RunAdbSync` gọi `WaitForExit()` không timeout; adb treo (thiết bị offline, `adb push` kẹt) thì `Connect`/`PushServer` treo vĩnh viễn, `Dispose` chờ theo qua `countdownEvent.Wait()`.
- Vị trí: `TqkLibrary.Scrcpy/Scrcpy.cs:304-319`.
- Vì sao nên làm: cùng hậu quả với mục accept ở trên nhưng ở bước adb; cần timeout + kill process.
- Ngày ghi: 2026-11-30.

### [Vừa] `CancellationToken` của `AdbHelper` không có tác dụng thật

- Vấn đề: `PushServerAsync`/`RunServerWithAdbAsync` `await` đọc hết stdout/stderr (không nhận token) TRƯỚC khi `WaitForExitAsync(token)`, nên huỷ không dừng được khi process còn chạy; huỷ xong cũng không kill process. Tương tự `QueryScreenSizeViaAdbAsync` chỉ truyền token cho `Task.Run`.
- Vị trí: `TqkLibrary.Scrcpy/Helpers/AdbHelper.cs:29-32`, `:47-50`; `TqkLibrary.Scrcpy/Scrcpy.cs:574-575`.
- Vì sao nên làm: `ListSupportAsync(..., token)` hứa huỷ được nhưng thực tế không.
- Ngày ghi: 2026-11-30.

### [Vừa] `Stop` treo vĩnh viễn khi thread chưa từng được tạo

- Vấn đề: `_threadHandle` khởi tạo bằng `INVALID_HANDLE_VALUE`, mà giá trị này chính là pseudo-handle của process hiện tại; `Video/Audio/Control::Stop` gọi `WaitForSingleObject(INVALID_HANDLE_VALUE, INFINITE)` nếu `Start` chưa chạy, tức chờ chính process kết thúc.
- Vị trí: `TqkLibrary.ScrcpyNative/Video.cpp:37-42`, `TqkLibrary.ScrcpyNative/Audio.cpp:27-32`, `TqkLibrary.ScrcpyNative/Control.cpp:32-37`, đường gặp: `TqkLibrary.ScrcpyNative/ScrcpyInstance.cpp:35-43`
- Vì sao: `Init` của video/audio lỗi thì `ScrcpyInstance::Connect` trả false, `delete instance` gọi `Stop` trên thread chưa start, treo `Connect` (đang giữ `_mutex_instance`). Sửa: khởi tạo handle bằng `NULL` và kiểm `!= NULL`; `CreateEvent` lỗi cũng trả `NULL` chứ không phải `INVALID_HANDLE_VALUE`.
- Ngày ghi: 2026-11-30

### [Vừa] P/Invoke trả `bool` C++ (1 byte) nhưng C# marshal thành BOOL 4 byte

- Vấn đề: Các hàm export trả `bool` (ScrcpyConnect, ScrcpyControlCommand, ScrcpyGetScreenShot, IsHaveScrcpyInstance, D3DImageViewRender, ScrcpyIsNewFrame...) nhưng `DllImport` không có `[return: MarshalAs(UnmanagedType.I1)]`; tham số `ref bool isNewtargetView` cũng thiếu `U1`.
- Vị trí: `TqkLibrary.Scrcpy/NativeWrapper.cs:51-130`
- Vì sao: C# đọc cả EAX, 3 byte cao là rác nên `false` có thể thành `true` (ví dụ Connect lỗi mà báo thành công). Sửa: thêm `[return: MarshalAs(UnmanagedType.I1)]` và `[MarshalAs(UnmanagedType.U1)]` cho tham số bool.
- Ngày ghi: 2026-11-30

### [Vừa] `Scroll(Point, ...)`/`ScrollPercent` đảo tham số cuộn dọc và ngang

- Vấn đề: Hai overload nhận `(hScroll, vScroll)` rồi gọi `Scroll(x, y, hScroll, vScroll)`, trong khi chữ ký đích là `(x, y, vScroll, hScroll)`.
- Vị trí: `TqkLibrary.Scrcpy/ScrcpyControlHelper.cs:223-238`
- Vì sao: gọi cuộn dọc lại thành cuộn ngang. Sửa: truyền `vScroll, hScroll` đúng thứ tự (và cân nhắc thống nhất thứ tự tham số giữa các overload).
- Ngày ghi: 2026-11-30

### [Vừa] `Swipe`/`SwipeAsync` chia cho 0 khi `duration < delayStep`

- Vấn đề: `times = duration / delayStep` rồi `(x2 - x1) / times` không chặn `times == 0` (khác với `SwipeSpeed` có chặn); `delayStep = 0` cũng chia cho 0.
- Vị trí: `TqkLibrary.Scrcpy/ScrcpyControlHelper.cs:265-267`, `TqkLibrary.Scrcpy/ScrcpyControlHelper.cs:314-316`
- Vì sao: ném `DivideByZeroException` sau khi đã gửi ACTION_DOWN, ngón tay ảo bị kẹt trên màn hình. Sửa: kiểm tham số đầu hàm, `times = Math.Max(1, ...)`.
- Ngày ghi: 2026-11-30

### [Vừa] `ScrcpyAudioStream.Read` gọi native không giữ `countdownEvent`

- Vấn đề: `NativeWrapper.ScrcpyReadAudioRaw(_scrcpy.Handle, ...)` chạy ngoài cơ chế `TryAddCount/Signal` mà mọi lệnh native khác dùng, và có thể chờ tới 100 ms trong native.
- Vị trí: `TqkLibrary.Scrcpy/ScrcpyAudioStream.cs:90-99`
- Vì sao: `Dispose` trên thread khác gọi `ScrcpyFree` trong lúc đang đọc là use-after-free. Sửa: thêm hàm internal trong `Scrcpy` bọc lời gọi bằng `countdownEvent` như `SendControl`.
- Ngày ghi: 2026-11-30

### [Vừa] Audio chỉ giữ một frame mới nhất, đọc chậm là mất mẫu

- Vấn đề: `AudioDecoder` giữ duy nhất `_decoding_frame`; `ReadAudioRaw` chỉ trả frame có `pts > last_pts`, frame giải mã giữa hai lần đọc bị ghi đè.
- Vị trí: `TqkLibrary.ScrcpyNative/AudioDecoder.cpp:71-77`
- Vì sao: consumer `ScrcpyAudioStream` đọc chậm hơn ~1 frame (10-20 ms) là audio bị rỗ/nhảy. Sửa: dùng hàng đợi frame (hoặc FIFO `AVAudioFifo`) có giới hạn.
- Ngày ghi: 2026-11-30

### [Thấp] Đối tượng không Dispose bị giữ sống tới hết process

- Vấn đề: constructor đăng ký `AppDomain.ProcessExit += TerminationHandler`, delegate này giữ tham chiếu tới instance nên finalizer `~Scrcpy` không bao giờ chạy được; quên `Dispose` thì handle native và delegate bị giữ tới lúc thoát app. Finalizer (nếu chạy) lại gọi `Stop()` và `countdownEvent.Wait()` trên object managed, không an toàn trong finalizer.
- Vị trí: `TqkLibrary.Scrcpy/Scrcpy.cs:112-124`, `TqkLibrary.Scrcpy/Scrcpy.cs:143-161`.
- Vì sao nên làm: ghi rõ trong tài liệu là bắt buộc Dispose, hoặc dùng weak handler.
- Ngày ghi: 2026-11-30.

### [Thấp] Dọn code thừa trong `Scrcpy`

- Vấn đề: `UhdiOutputCallback` copy buffer rồi queue một work item rỗng (tốn cấp phát mỗi gói); `_physicalScreenSizeLock` khai báo nhưng không dùng, `_physicalScreenSizeCache` đọc/ghi từ nhiều thread không khoá.
- Vị trí: `TqkLibrary.Scrcpy/Scrcpy.cs:591-599`, `TqkLibrary.Scrcpy/Scrcpy.cs:341-342`, `:546`, `:558`.
- Vì sao nên làm: dọn code chết, tránh hiểu nhầm là đã đồng bộ.
- Ngày ghi: 2026-11-30.

### [Thấp] Chưa có project test tự động

- Vấn đề: repo chỉ có `TestConsole`/`TestRenderWpf` chạy tay; phần thuần C# như `ScrcpyServerListSupport.Parse`, dựng tham số `ScrcpyServerConfig`, `ScrcpyControlHelper` (encode lệnh control) chưa có unit test.
- Vị trí: `TqkLibrary.Scrcpy/ListSupport/ScrcpyServerListSupport.cs`, `TqkLibrary.Scrcpy/Control/ScrcpyControlHelper.cs`.
- Vì sao nên làm: các phần này dễ vỡ khi cập nhật phiên bản scrcpy server.
- Ngày ghi: 2026-11-30.

### [Thấp] `delete` thay vì `delete[]` cho buffer control

- Vấn đề: `_buffer = new BYTE[...]` nhưng hủy bằng `delete this->_buffer`.
- Vị trí: `TqkLibrary.ScrcpyNative/Control.cpp:17-20`
- Vì sao: undefined behavior theo chuẩn C++. Sửa: `delete[]`.
- Ngày ghi: 2026-11-30

### [Thấp] `Random` static dùng chung nhiều thread trong helper control

- Vấn đề: `IControlHelper.random` và `ScrcpyControl.random` là `static Random`, gọi từ nhiều thread (Tap/Swipe song song, SetClipboard); `Random` không thread-safe, khi hỏng trạng thái sẽ trả 0 mãi.
- Vị trí: `TqkLibrary.Scrcpy/ScrcpyControlHelper.cs:16`, `TqkLibrary.Scrcpy/Control/ScrcpyControl.cs:17`
- Vì sao: pointerId/sequence trùng nhau giữa các thao tác. Sửa: khóa khi gọi hoặc dùng `Interlocked.Increment` cho id/sequence.
- Ngày ghi: 2026-11-30

### [Thấp] `Tap`/`Key`/`Swipe` bị hủy giữa chừng để lại phím/ngón tay đang nhấn

- Vấn đề: Bản đồng bộ dùng `Task.Delay(..., ct).Wait()` và bản async `await Task.Delay(..., ct)` giữa DOWN và UP; hủy token thì ném ngoại lệ và không gửi UP.
- Vị trí: `TqkLibrary.Scrcpy/ScrcpyControlHelper.cs:76`, `TqkLibrary.Scrcpy/ScrcpyControlHelper.cs:180`, `TqkLibrary.Scrcpy/ScrcpyControlHelper.cs:263-286`
- Vì sao: thiết bị coi như vẫn giữ nhấn. Sửa: gửi UP trong `finally`.
- Ngày ghi: 2026-11-30
