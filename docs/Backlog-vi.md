# Backlog

### [Vừa] Audio chỉ giữ một frame mới nhất, đọc chậm là mất mẫu

- Vấn đề: `AudioDecoder` giữ duy nhất `_decoding_frame`; `ReadAudioRaw` chỉ trả frame có `pts > last_pts`, frame giải mã giữa hai lần đọc bị ghi đè.
- Vị trí: `TqkLibrary.ScrcpyNative/AudioDecoder.cpp:71-77`
- Vì sao: consumer `ScrcpyAudioStream` đọc chậm hơn ~1 frame (10-20 ms) là audio bị rỗ/nhảy. Sửa: dùng hàng đợi frame (hoặc FIFO `AVAudioFifo`) có giới hạn.
- Ngày ghi: 2026-11-30

### [Vừa] `Stop` không huỷ được `Connect` đang chạy, handle gán sau `Stop` bị rò tới khi GC

- Vấn đề: `Stop` chỉ dừng instance native đã có, nên gọi `Stop` lúc `Connect` còn đang chờ thì không có tác dụng, `Connect` vẫn chạy tiếp và có thể trả true. Nếu `Stop` chạy xen giữa lúc `ScrcpyConnect` trả true và lúc gán `_serverProcess`/`_activeSockets` thì hai trường này được gán sau khi `Stop` đã dọn xong: process adb và socket không ai đóng cho tới lần `Stop` sau hoặc khi GC.
- Vị trí: `TqkLibrary.Scrcpy/Scrcpy.cs:378-384`, `TqkLibrary.Scrcpy/Scrcpy.cs:501-518`.
- Vì sao nên làm: người dùng bấm dừng trong lúc đang kết nối thì vẫn thành phiên mới, hoặc sót server process. Hướng sửa: token huỷ riêng cho mỗi lần `Connect`, kiểm lại sau khi gán handle; không giữ khoá qua lệnh adb.
- Ngày ghi: 2026-12-29.

### [Vừa] `Stop`/`Dispose` treo khi phía bên kia không đóng socket

- Vấn đề: `SocketWrapper::Stop` chỉ gọi `shutdown(SD_BOTH)`, sau đó `Stop` chờ thread với `INFINITE`. Trên Windows, `recv(MSG_WAITALL)` đang chờ không trả về cho tới khi phía bên kia cũng đóng kết nối. Socket phía C# và process adb chỉ được đóng sau khi hàm native trả về.
- Vị trí: `TqkLibrary.ScrcpyNative/SocketWrapper.cpp:45-47`, `TqkLibrary.ScrcpyNative/Video.cpp:40-45`, `TqkLibrary.Scrcpy/Scrcpy.cs` (`Stop`).
- Vì sao nên làm: bình thường adb đóng ngay nên không thấy, nhưng adb bị treo thì `Stop` và `Dispose` treo theo. Đã tái hiện với socket giả không đóng kết nối, chưa tái hiện với adb thật. Hướng sửa: `CancelIoEx` trên socket, hoặc kill process adb trước khi chờ thread.
- Ngày ghi: 2026-12-29.

### [Vừa] `VideoConfig.Angle` ghi theo culture của máy

- Vấn đề: `angle={Angle.Value}` dùng culture hiện tại, nên máy đặt tiếng Việt gửi `angle=1,5` và server không đọc được. Số nguyên không bị.
- Vị trí: `TqkLibrary.Scrcpy/Configs/VideoConfig.cs`, cuối `GetArguments`.
- Vì sao nên làm: kết nối thất bại tuỳ theo máy. Sửa: dùng `CultureInfo.InvariantCulture` như `camera_zoom`.
- Ngày ghi: 2026-12-29.

### [Vừa] `ScrcpyAudioStream.Read` chiếm 100% một nhân CPU khi phiên không có audio

- Vấn đề: phiên không bật audio thì `Scrcpy::ReadAudioRaw` để `waitHandle` là NULL nên trả -1 ngay, không chờ `waitFrameTime`; vòng `while (true)` của `Read` lặp lại liên tục tới khi mất kết nối.
- Vị trí: `TqkLibrary.ScrcpyNative/Scrcpy.cpp:196-227`, `TqkLibrary.Scrcpy/ScrcpyAudioStream.cs:75-105`.
- Vì sao nên làm: gọi `GetAudioStream` trên phiên không audio là lỗi dễ mắc, hậu quả là treo thread đọc và ngốn CPU mà không báo gì. Hướng sửa: phân biệt "không có audio" với "chưa có frame", rồi trả 0 hoặc ném lỗi.
- Ngày ghi: 2026-12-29.

### [Thấp] `ConnectionTimeout = 0` không nhất quán khi có video

- Vấn đề: bước accept coi 0 là chờ không hạn, còn native chờ frame đầu 0 ms nên kết nối gần như luôn thất bại; số âm thì cả hai chờ vô hạn.
- Vị trí: `TqkLibrary.Scrcpy/Configs/ScrcpyDeployConfig.cs`, `TqkLibrary.ScrcpyNative/Video.cpp`.
- Vì sao nên làm: cùng một giá trị mang hai nghĩa. Thấy khi đọc code, chưa tái hiện.
- Ngày ghi: 2026-12-29.

### [Thấp] `SwipeSpeed`/`SwipeSpeedAsync` có thể lệch điểm đích ở bước cuối

- Vấn đề: chia nguyên làm lần MOVE cuối không trùng điểm đích, UP nhảy thẳng tới đích.
- Vị trí: `TqkLibrary.Scrcpy/ScrcpyControlHelper.cs`.
- Vì sao nên làm: cử chỉ kết thúc bằng một cú nhảy nhỏ. Sửa giống `Swipe`: gửi MOVE tới đích trước UP.
- Ngày ghi: 2026-12-29.

### [Thấp] Đối tượng không Dispose bị giữ sống tới hết process

- Vấn đề: constructor đăng ký `AppDomain.ProcessExit += TerminationHandler`, delegate này giữ tham chiếu tới instance nên finalizer `~Scrcpy` không bao giờ chạy được; quên `Dispose` thì handle native và delegate bị giữ tới lúc thoát app. Finalizer (nếu chạy) lại gọi `Stop()` và `countdownEvent.Wait()` trên object managed, không an toàn trong finalizer.
- Vị trí: `TqkLibrary.Scrcpy/Scrcpy.cs:112-124`, `TqkLibrary.Scrcpy/Scrcpy.cs:143-161`.
- Vì sao nên làm: ghi rõ trong tài liệu là bắt buộc Dispose, hoặc dùng weak handler.
- Ngày ghi: 2026-11-30.

### [Thấp] Chưa có project test tự động

- Vấn đề: repo chỉ có `TestConsole`/`TestRenderWpf` chạy tay; phần thuần C# như `ScrcpyServerListSupport.Parse`, dựng tham số `ScrcpyServerConfig`, `ScrcpyControlHelper` (encode lệnh control) chưa có unit test.
- Vị trí: `TqkLibrary.Scrcpy/ListSupport/ScrcpyServerListSupport.cs`, `TqkLibrary.Scrcpy/Control/ScrcpyControlHelper.cs`.
- Vì sao nên làm: các phần này dễ vỡ khi cập nhật phiên bản scrcpy server.
- Ngày ghi: 2026-11-30.
