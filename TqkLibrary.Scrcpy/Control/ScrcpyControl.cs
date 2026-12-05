using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TqkLibrary.Scrcpy.Enums;
using TqkLibrary.Scrcpy.Interfaces;

namespace TqkLibrary.Scrcpy.Control
{
    internal class ScrcpyControl : IControl
    {
        static readonly Random random = new Random();

        // Random is not thread-safe; SetClipboard may be called from several threads.
        static int NextSequence()
        {
            lock (random) return random.Next();
        }
        internal ScrcpyControl(Scrcpy scrcpy)
        {
            this.Scrcpy = scrcpy;

            this.NativeOnClipboardReceivedDelegate = NativeOnClipboardReceived;
            if (!this.Scrcpy.RegisterClipboardEvent(NativeOnClipboardReceivedDelegate))
                throw new InvalidOperationException();

            this.NativeOnClipboardAcknowledgementDelegate = NativeClipboardAcknowledgementReceived;
            if (!this.Scrcpy.RegisterClipboardAcknowledgementEvent(NativeOnClipboardAcknowledgementDelegate))
                throw new InvalidOperationException();
        }
        public Scrcpy Scrcpy { get; }

        bool SendControl(byte[] command) => this.Scrcpy.SendControl(command);

        #region BasicCommand
        public bool BackOrScreenOn(AndroidKeyEventAction KeyEventAction)
            => SendControl(ScrcpyControlHelper.BackOrScreenOn(KeyEventAction));
        public bool CollapsePanel()
            => SendControl(ScrcpyControlHelper.CollapsePanel());
        public bool ExpandNotificationPanel()
            => SendControl(ScrcpyControlHelper.ExpandNotificationPanel());
        public bool ExpandSettingsPanel()
            => SendControl(ScrcpyControlHelper.ExpandSettingsPanel());
        public bool GetClipboard(CopyKey copyKey)
            => SendControl(ScrcpyControlHelper.GetClipboard(copyKey));
        public bool InjectKeycode(
            AndroidKeyEventAction action,
            AndroidKeyCode keycode,
            uint repeat = 1,
            AndroidKeyEventMeta metaState = AndroidKeyEventMeta.META_NONE)
            => SendControl(ScrcpyControlHelper.InjectKeycode(action, keycode, repeat, metaState));
        public bool InjectScrollEvent(Rectangle position, float vScroll, float hScroll = 0, AndroidMotionEventButton button = AndroidMotionEventButton.BUTTON_PRIMARY)
            => SendControl(ScrcpyControlHelper.InjectScrollEvent(position, vScroll, hScroll, button));
        public bool InjectText(string text)
            => SendControl(ScrcpyControlHelper.InjectText(text));
        public bool InjectTouchEvent(AndroidMotionEventAction action, long pointerId, Rectangle position, float pressure, AndroidMotionEventButton buttons, AndroidMotionEventButton actionButton)
            => SendControl(ScrcpyControlHelper.InjectTouchEvent(action, pointerId, position, pressure, buttons, actionButton));
        public bool RotateDevice()
            => SendControl(ScrcpyControlHelper.RotateDevice());
        public bool SetClipboard(string text, bool paste)
            => SendControl(ScrcpyControlHelper.SetClipboard(text, paste, NextSequence()));
        public bool SetClipboard(string text, bool paste, long sequence)
            => SendControl(ScrcpyControlHelper.SetClipboard(text, paste, sequence));
        public bool SetDisplayPower(bool on)
            => SendControl(ScrcpyControlHelper.SetDisplayPower(on));
        public bool OpenHardKeyboardSetting()
            => SendControl(ScrcpyControlHelper.OpenHardKeyboardSetting());
        public bool StartApp(string name)
            => SendControl(ScrcpyControlHelper.StartApp(name));
        public bool ResetVideo()
            => SendControl(ScrcpyControlHelper.ResetVideo());
        public bool CameraSetTorch(bool on)
            => SendControl(ScrcpyControlHelper.CameraSetTorch(on));
        public bool CameraZoomIn()
            => SendControl(ScrcpyControlHelper.CameraZoomIn());
        public bool CameraZoomOut()
            => SendControl(ScrcpyControlHelper.CameraZoomOut());
        public bool ResizeDisplay(ushort width, ushort height)
            => SendControl(ScrcpyControlHelper.ResizeDisplay(width, height));
        public bool ScanFile(string path)
            => SendControl(ScrcpyControlHelper.ScanFile(path));
        #endregion

        #region Event
        public event OnDataReceived<string>? OnClipboardReceived;
        public event OnDataReceived<long>? OnSetClipboardAcknowledgement;
        #endregion

        #region Native Event
        //hold for gc not release this delegate
        readonly NativeOnClipboardReceivedDelegate NativeOnClipboardReceivedDelegate;
        readonly NativeOnClipboardAcknowledgementDelegate NativeOnClipboardAcknowledgementDelegate;
        void NativeOnClipboardReceived(IntPtr intPtr, int length)
        {
            if (length == 0)
            {
                ThreadPool.QueueUserWorkItem((o) =>//use thread pool for not hold native thread
                {
                    OnClipboardReceived?.Invoke(this, string.Empty);
                });
            }
            else
            {
                byte[] buffer = new byte[length];
                Marshal.Copy(intPtr, buffer, 0, length);
                ThreadPool.QueueUserWorkItem((o) =>//use thread pool for not hold native thread
                {
                    OnClipboardReceived?.Invoke(this, Encoding.UTF8.GetString(buffer));
                });
            }
        }
        void NativeClipboardAcknowledgementReceived(long sequence)
        {
            ThreadPool.QueueUserWorkItem((o) =>//use thread pool for not hold native thread
            {
                OnSetClipboardAcknowledgement?.Invoke(this, sequence);
            });
        }
        #endregion
    }
}
