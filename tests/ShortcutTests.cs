using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace HuaZhi
{
    static partial class Checks
    {
        // Route synthetic input through the real settings window. Never inject system-wide keystrokes.
        static bool ShortcutKey(Window w, Key key, bool up = false)
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(w).EnsureHandle());
            var args = new KeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,key) {
                RoutedEvent=up ? Keyboard.PreviewKeyUpEvent : Keyboard.PreviewKeyDownEvent
            };
            w.RaiseEvent(args);
            return args.Handled;
        }

        static string Caps(Window w)
        {
            return string.Join(" + ",Field<Panel>(w,"Keys").Children.OfType<Border>().Select(b=>((TextBlock)b.Child).Text));
        }

        static void StartRecording(Window w)
        {
            var record=Field<Button>(w,"RecordShortcut");
            Equal(true,record!=null && record.IsEnabled && record.Focusable);
            Click(w,"RecordShortcut");
            Equal(false,Field<Button>(w,"Save").IsEnabled);
        }

        static void RecordKeys(Window w, params Key[] keys)
        {
            StartRecording(w);
            foreach (var key in keys) Equal(true,ShortcutKey(w,key));
            foreach (var key in keys.Reverse()) ShortcutKey(w,key,true);
        }

        static void TestShortcutRecordingSavesOnlyCompleteCombinations()
        {
            Settings saved=null;
            var initial=Config();
            var stub=new CatalogStub();
            var panel=new SettingsWindow(initial,s=>saved=s,new SettingsClient(stub));
            var w=panel.View;
            try
            {
                Equal(null,w.FindName("Shortcut"));
                Equal("Alt + Q",Caps(w));
                Equal(false,Field<Expander>(w,"Advanced").IsExpanded);
                RecordKeys(w,Key.RightAlt,Key.D0);
                Equal("Alt + 0",Caps(w));
                RecordKeys(w,Key.LeftCtrl,Key.F1);
                Equal("Ctrl + F1",Caps(w));
                RecordKeys(w,Key.LeftShift,Key.RightCtrl,Key.LeftAlt,Key.F11);
                Equal("Ctrl + Alt + Shift + F11",Caps(w));
                Equal(true,AutomationProperties.GetName(Field<Button>(w,"RecordShortcut")).Contains(Caps(w)));
                panel.ShowUpdate(PackageForTests(),"");
                Click(w,"Release");
                Equal(true,Field<TextBlock>(w,"UpdateStatus").Text.Contains("保存"));
                Equal(0,stub.Calls);
                Equal(null,saved);
                Equal("Alt + Q",initial.Hotkey);
                Click(w,"Save");
                Equal("Ctrl + Alt + Shift + F11",saved.Hotkey);
                Equal(initial.Model,saved.Model);
                Equal(initial.ResolveKey(),saved.ResolveKey());
            }
            finally { w.Close(); }
        }

        static void TestInvalidKeyEscapeAndTabPreserveLastShortcut()
        {
            Settings saved=null;
            var panel=new SettingsWindow(Config(),s=>saved=s);
            var w=panel.View;
            try
            {
                RecordKeys(w,Key.LeftCtrl,Key.J);
                foreach (var combo in new[] { new[]{Key.A},new[]{Key.LeftShift,Key.Q},new[]{Key.LeftAlt,Key.F4},
                    new[]{Key.LeftCtrl,Key.F12},new[]{Key.LeftCtrl,Key.NumPad1},new[]{Key.LWin,Key.LeftCtrl,Key.K} })
                {
                    StartRecording(w);
                    foreach (var key in combo) ShortcutKey(w,key);
                    var hint=Field<TextBlock>(w,"ShortcutHint");
                    string warning=hint.Text;
                    foreach (var key in combo.Reverse()) ShortcutKey(w,key,true);
                    Equal(warning,hint.Text);
                    Equal(false,Field<Button>(w,"Save").IsEnabled);
                    Click(w,"Save");
                    Equal(null,saved);
                    Equal(true,ShortcutKey(w,Key.Escape));
                    Equal(true,ShortcutKey(w,Key.Escape));
                    ShortcutKey(w,Key.Escape,true);
                    Equal("Ctrl + J",Caps(w));
                }
                StartRecording(w);
                Equal(false,panel.CloseForSelection());
                ShortcutKey(w,Key.LeftAlt);
                Equal(true,Caps(w).Contains("Alt"));
                ShortcutKey(w,Key.LeftAlt,true);
                Equal(false,Caps(w).Contains("Alt"));
                Equal(false,ShortcutKey(w,Key.Tab));
                Equal("Ctrl + J",Caps(w));
                StartRecording(w);
                Click(w,"RecordShortcut");
                Equal("Ctrl + J",Caps(w));
                StartRecording(w);
                Click(w,"ResetShortcut");
                Equal("Alt + Q",Caps(w));
                Equal(null,saved);
                Click(w,"Save");
                Equal("Alt + Q",saved.Hotkey);
            }
            finally { w.Close(); }
        }

        static void TestShortcutConflictPreservesActiveRegistrationAndDraft()
        {
            using (var first=new Hotkeys())
            using (var other=new Hotkeys())
            {
                var initial=Config().Edit(Service,"demo-vision","Ctrl+Alt+Shift+F7",false,"");
                first.Apply(initial.Hotkey,delegate{});
                other.Apply("Ctrl+Alt+Shift+F8",delegate{});
                Settings saved=null;
                var w=new SettingsWindow(initial,s=>first.Apply(s.Hotkey,()=>saved=s)).View;
                try
                {
                    Field<TextBox>(w,"Model").Text="new-model";
                    RecordKeys(w,Key.LeftCtrl,Key.LeftAlt,Key.RightShift,Key.F8);
                    Click(w,"Save");
                    Equal(null,saved);
                    Equal(true,Field<TextBlock>(w,"Error").Text.Contains("占用"));
                    Equal(false,Field<Expander>(w,"Advanced").IsExpanded);
                    Equal(initial.Hotkey,first.Active);
                    Equal("Ctrl + Alt + Shift + F8",Caps(w));
                    RecordKeys(w,Key.RightShift,Key.LeftCtrl,Key.LeftAlt,Key.F9);
                    Click(w,"Save");
                    Equal("new-model",saved.Model);
                    Equal("Ctrl + Alt + Shift + F9",first.Active);
                }
                finally { w.Close(); }
            }
        }

        static void TestRegisteredHotkeyDuringRecordingDoesNotSelect()
        {
            int picks=0;
            using (var app=new Tray("unused",new CatalogStub(),delegate(out System.Drawing.Rectangle rect) {
                picks++; rect=System.Drawing.Rectangle.Empty; return null;
            }))
            {
                var initial=Config().Edit(Service,"demo-vision","Ctrl+Alt+Shift+F10",false,"");
                var hotkeys=TrayField<Hotkeys>(app,"hotkeys");
                hotkeys.Apply(initial.Hotkey,delegate{});
                var editor=new SettingsWindow(initial,s=>{});
                var w=editor.View;
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                typeof(Tray).GetField("settings",flags).SetValue(app,initial);
                typeof(Tray).GetField("editor",flags).SetValue(app,editor);
                w.Closed+=delegate { typeof(Tray).GetField("editor",flags).SetValue(app,null); };
                RecordKeys(w,Key.LeftCtrl,Key.A);
                StartRecording(w);
                SendMessage(hotkeys.Handle,0x0312,(IntPtr)1,IntPtr.Zero);
                Equal(0,picks);
                Equal(initial.Hotkey,Caps(w));
                Equal(true,Field<Button>(w,"Save").IsEnabled);
                SendMessage(hotkeys.Handle,0x0312,(IntPtr)1,IntPtr.Zero);
                Equal(1,picks);
            }
        }

        static void TestLongShortcutFitsWithoutCoveringEditAction()
        {
            var w=new SettingsWindow(Config(),s=>{}).View;
            try
            {
                foreach (var key in new[]{Key.F11,Key.W})
                {
                    RecordKeys(w,Key.LeftCtrl,Key.LeftShift,Key.LeftAlt,key);
                    foreach (int width in new[]{464,320,390})
                    {
                        var root=Layout(w,width,370);
                        var edit=Field<TextBlock>(w,"ShortcutAction");
                        var last=Field<Panel>(w,"Keys").Children.OfType<Border>().Last();
                        Equal(true,Field<TextBlock>(w,"ShortcutTitle").ActualHeight<40);
                        Equal(true,edit.ActualWidth>=23 && edit.TranslatePoint(new Point(edit.ActualWidth,0),root).X<=width-12);
                        Equal(true,last.TranslatePoint(new Point(last.ActualWidth,0),root).X<=edit.TranslatePoint(new Point(),root).X);
                    }
                }
            }
            finally { w.Close(); }
        }
    }
}
