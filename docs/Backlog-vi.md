# Backlog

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
