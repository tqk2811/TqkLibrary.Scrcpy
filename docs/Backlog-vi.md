# Backlog

### [Vừa] Audio chỉ giữ một frame mới nhất, đọc chậm là mất mẫu

- Vấn đề: `AudioDecoder` giữ duy nhất `_decoding_frame`; `ReadAudioRaw` chỉ trả frame có `pts > last_pts`, frame giải mã giữa hai lần đọc bị ghi đè.
- Vị trí: `TqkLibrary.ScrcpyNative/AudioDecoder.cpp:71-77`
- Vì sao: consumer `ScrcpyAudioStream` đọc chậm hơn ~1 frame (10-20 ms) là audio bị rỗ/nhảy. Sửa: dùng hàng đợi frame (hoặc FIFO `AVAudioFifo`) có giới hạn.
- Ngày ghi: 2026-11-30

### [Vừa] `Stop` không huỷ được `Connect` đang chạy

- Vấn đề: `Stop` chỉ dừng instance native đã có, nên gọi `Stop` lúc `Connect` còn đang chờ (adb, accept, tên thiết bị, frame đầu) thì không có tác dụng, `Connect` vẫn chạy tiếp và có thể trả true. `Dispose` thì chờ `Connect` xong, nên với `ConnectionTimeout` <= 0 mà server treo giữa chừng thì chờ vô hạn.
- Vị trí: `TqkLibrary.Scrcpy/Scrcpy.cs:197` (`Connect`), `TqkLibrary.Scrcpy/Scrcpy.cs:506` (`Stop`).
- Vì sao nên làm: người dùng bấm dừng trong lúc đang kết nối thì vẫn thành phiên mới. Hướng sửa: token huỷ riêng cho mỗi lần `Connect`; không giữ khoá qua lệnh adb.
- Ghi chú: phần rò handle khi `Stop` chạy đúng lúc `Connect` vừa thành công đã hết từ commit `fefd17b`: `Connect` thấy phiên đã kết thúc thì gọi `Stop` lần nữa.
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

### [Thấp] `GetScreenShot` trả null khi kích thước frame lẻ

- Vấn đề: `FrameConventer::Convert` trả false ngay khi chiều rộng hoặc cao lẻ (`w % 2 != 0 || h % 2 != 0`), nên `GetScreenShot` trả null, trong khi hiển thị thì đã chạy được với kích thước lẻ.
- Vị trí: `TqkLibrary.ScrcpyNative/FrameConventer.cpp:21`, `TqkLibrary.Scrcpy/Scrcpy.cs` (`GetScreenShot`).
- Vì sao nên làm: chụp ảnh thất bại mà không báo lý do. Chỉ gặp khi encoder cho kích thước lẻ.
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
