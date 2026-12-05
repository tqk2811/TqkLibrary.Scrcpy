# Backlog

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

### [Thấp] `Scrcpy::ReadAudioRaw`/`ReadAudioFrame` chờ trên event handle sau khi đã nhả mutex

- Vấn đề: `waitHandle` lấy từ `_audio->GetWaitHanlde()` trong `_mutex`, rồi `WaitForSingleObject(waitHandle, waitFrameTime)` chạy ngoài khoá. `Scrcpy::Stop` (do disconnect callback) có thể `delete _scrcpyInstance` đúng lúc đó, `~Audio` `CloseHandle` event, nên lệnh chờ dùng handle đã đóng (giá trị handle có thể đã bị tái dùng cho object khác).
- Vị trí: `TqkLibrary.ScrcpyNative/Scrcpy.cpp:188-219`, `TqkLibrary.ScrcpyNative/Scrcpy.cpp:221-250`.
- Vì sao nên làm: hiếm (chỉ khi mất kết nối lúc đang đọc audio) và chờ tối đa `waitFrameTime`, nhưng là truy cập handle đã giải phóng. Sửa: `DuplicateHandle` trong khoá rồi tự `CloseHandle` sau khi chờ, hoặc giữ event ở `Scrcpy` (sống lâu hơn instance).
- Ngày ghi: 2026-12-06.

### [Thấp] Dựng tham số server bằng `ToLower()` theo culture hiện tại

- Vấn đề: tên enum/bool/SCID chuyển thành chữ thường bằng `ToLower()` (culture hiện tại) khi dựng dòng lệnh cho scrcpy server. Hiện chưa lỗi vì không tên enum nào có chữ `I` hoa, nhưng thêm giá trị như `Internal` thì máy culture tr-TR/az sinh `ınternal` và server từ chối.
- Vị trí: `TqkLibrary.Scrcpy/Configs/AudioConfig.cs:75`, `TqkLibrary.Scrcpy/Configs/CameraConfig.cs:79`, `TqkLibrary.Scrcpy/Configs/ScrcpyServerConfig.cs:175`, `:187`, `:190`, `TqkLibrary.Scrcpy/Extensions.cs:110`.
- Vì sao nên làm: chuỗi máy đọc phải dùng `ToLowerInvariant()`; sửa rẻ, phòng lỗi khi cập nhật enum theo bản server mới.
- Ngày ghi: 2026-12-06.

### [Thấp] `ConnectWithListener` không chạy `adb reverse --remove` khi thất bại sau bước reverse

- Vấn đề: sau khi `adb reverse` thành công, các nhánh thất bại (accept timeout, đọc tên thiết bị lỗi, `ScrcpyConnect` trả false) chỉ đóng socket và kill server process, không gỡ reverse; rule reverse tồn tại tới lần Connect sau (lần đó tự remove).
- Vị trí: `TqkLibrary.Scrcpy/Scrcpy.cs:258-325`.
- Vì sao nên làm: dọn sạch trạng thái trên thiết bị khi lỗi; ảnh hưởng nhỏ vì lần Connect sau tự remove.
- Ngày ghi: 2026-12-06.

### [Thấp] `Connect` kiểm `IsHaveScrcpyInstance` rồi hành động không có khoá (check-then-act)

- Vấn đề: hai thread gọi `Connect` đồng thời cùng thấy chưa có instance rồi cùng đi tiếp, có thể tạo hai phiên chồng nhau.
- Vị trí: `TqkLibrary.Scrcpy/Scrcpy.cs` :178.
- Vì sao nên làm: bọc kiểm tra và tạo instance trong cùng một khoá; hiếm vì thường chỉ một thread gọi Connect.
- Ngày ghi: 2026-12-06.
