using System;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HuaZhi
{
    static partial class Checks
    {
        sealed class SlowUpdate : HttpMessageHandler
        {
            public readonly TaskCompletionSource<HttpResponseMessage> Pending = new TaskCompletionSource<HttpResponseMessage>();
            public int Calls;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,System.Threading.CancellationToken stop)
            {
                if (++Calls>1) return Task.FromResult(ReleaseRedirect("v"+ReleaseInfo.Current));
                stop.Register(()=>Pending.TrySetCanceled());
                return Pending.Task;
            }
        }

        static void TestTrayCancelsUpdateAndCanRetryWithoutRestarting()
        {
            var http=new SlowUpdate();
            using (var app=new Tray("unused",http))
            {
                Action check=(Action)Delegate.CreateDelegate(typeof(Action),app,"CheckUpdates");
                check();
                PumpUntil(()=>http.Calls==1);
                app.PrioritizeInput();
                PumpUntil(()=>http.Pending.Task.IsCanceled && TrayField<string>(app,"updateError")!=null);
                Equal(null,TrayField<UpdatePackage>(app,"latest"));
                check();
                PumpUntil(()=>TrayField<UpdatePackage>(app,"latest")!=null);
                Equal(2,http.Calls);
                Equal(null,TrayField<string>(app,"updateError"));
            }
        }

        static void TestForegroundLookupInterruptsUpdateMetadataAndRunsNext()
        {
            var pending=new PendingRead();
            var stub=new CatalogStub();
            stub.Reply=()=>stub.Method==HttpMethod.Head ? ReleaseRedirect("v1.10.0") :
                new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StreamContent(pending)};
            using (var app=new Tray("unused",stub))
            {
                Action check=(Action)Delegate.CreateDelegate(typeof(Action),app,"CheckUpdates");
                check();
                PumpUntil(()=>pending.Started.IsSet);
                bool overlap=false;
                var models=new CatalogStub { Reply=()=> { overlap=!pending.Released; return JsonResult(ModelData); } };
                var panel=new SettingsWindow(Config(),s=>{},new SettingsClient(models));
                panel.RequestingModels+=app.PrioritizeInput;
                Click(panel.View,"FetchModels");
                PumpUntil(()=>pending.Released && models.Calls==1 && TrayField<string>(app,"updateError")!=null);
                Equal(false,overlap);
                Equal(null,TrayField<UpdatePackage>(app,"latest"));
                panel.View.Close();
            }
        }

        static T TrayField<T>(Tray app, string name) where T : class
        {
            return (T)typeof(Tray).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(app);
        }

        // Exercise the actual NotifyIcon window procedure. On .NET Framework the resulting
        // MouseClick has Clicks=0. Target only the test process, without moving the pointer.
        static void TrayMouse(NotifyIcon icon,params int[] messages)
        {
            const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
            var hwnd=((NativeWindow)typeof(NotifyIcon).GetField("window",flags).GetValue(icon)).Handle;
            var id=(int)typeof(NotifyIcon).GetField("id",flags).GetValue(icon);
            var notify=(int)typeof(NotifyIcon).GetField("WM_TRAYMOUSEMESSAGE",BindingFlags.NonPublic|BindingFlags.Static).GetRawConstantValue();
            Equal(true,hwnd!=IntPtr.Zero);
            foreach (int mouse in messages) SendMessage(hwnd,(uint)notify,(IntPtr)id,(IntPtr)mouse);
        }

        static void trayclick()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string dir=Path.Combine(Path.GetTempPath(),"HuaZhi-"+Guid.NewGuid().ToString("N"));
            string file=Path.Combine(dir,"settings.dat");
            try
            {
                Config().Edit(Service,"demo-vision","Ctrl+Alt+Shift+F10",false,"").Save(file);
                File.WriteAllText(Path.Combine(dir,"last-version.txt"),ReleaseInfo.Current.ToString());
                var data=File.ReadAllBytes(file);
                var stub=new CatalogStub { Reply=()=>ReleaseRedirect("v"+ReleaseInfo.Current) };
                using (var app=new Tray(file,stub))
                using (var timeout=new Timer { Interval=3500+SystemInformation.DoubleClickTime })
                using (var check=new Timer { Interval=30 })
                {
                    var icon=TrayField<NotifyIcon>(app,"tray");
                    bool opened=false, second=false;
                    EventHandler ready=null;
                    ready=delegate {
                        Application.Idle-=ready;
                        TrayMouse(icon,0x201,0x202);
                        check.Start();
                    };
                    check.Tick+=delegate {
                        var panel=TrayField<SettingsWindow>(app,"editor");
                        if (panel==null || !panel.View.IsVisible) return;
                        check.Stop();
                        opened=true;
                        panel.View.Close();
                        icon.ContextMenuStrip.Items[1].PerformClick();
                        var again=TrayField<SettingsWindow>(app,"editor");
                        second=again!=null && again.View.IsVisible;
                        if (again != null) again.View.Close();
                        app.ExitThread();
                    };
                    timeout.Tick+=delegate { app.ExitThread(); };
                    timeout.Start();
                    Application.Idle+=ready;
                    try { Application.Run(app); }
                    finally { Application.Idle-=ready; }
                    if (!opened) throw new Exception("Left click did not open settings");
                    Equal(true,second);
                    Equal(true,System.Linq.Enumerable.SequenceEqual(data,File.ReadAllBytes(file)));
                    Console.WriteLine("Tray: native single click and Settings item opened real panels; profile unchanged.");
                }
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }

        static void TestUpdateNotificationPreservesQuestionOrAnswer()
        {
            foreach (bool isPrompt in new[]{true,false})
            using (var app=new Tray("unused",new CatalogStub()))
            using (var chat=new Chat(new EndpointStub()))
            {
                PanelWindow panel=isPrompt ? (PanelWindow)new QuestionWindow(new Bitmap(24,22),(image,q,p,web)=>image.Dispose()) :
                    new AnswerWindow(Config(),chat,()=>{});
                var draft=Field<System.Windows.Controls.TextBox>(panel.View,isPrompt ? "Input" : "Question");
                draft.Text="尚未发送";
                bool closed=false;
                panel.View.Closed+=delegate { closed=true; };
                var field=typeof(Tray).GetField(isPrompt ? "prompt" : "answer",BindingFlags.Instance|BindingFlags.NonPublic);
                field.SetValue(app,panel);
                var icon=TrayField<NotifyIcon>(app,"tray");
                typeof(NotifyIcon).GetMethod("OnBalloonTipClicked",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(icon,null);
                Equal(false,closed);
                Equal("尚未发送",draft.Text);
                Equal(null,TrayField<SettingsWindow>(app,"editor"));
            }
        }

        static void TestTrayMenuKeepsThreeActionsAndRoundsSelection()
        {
            using (var app=new Tray("unused",new CatalogStub()))
            {
                var menu=TrayField<NotifyIcon>(app,"tray").ContextMenuStrip;
                Equal(4,menu.Items.Count);
                Equal("框选解读",menu.Items[0].Text);
                Equal(true,menu.Items[1].Text.StartsWith("设置",StringComparison.Ordinal));
                Equal(true,menu.Items[2] is ToolStripSeparator);
                Equal("退出划知",menu.Items[3].Text);
                if (SystemInformation.HighContrast) return;
                var first=(ToolStripMenuItem)menu.Items[0];
                first.ShortcutKeyDisplayString="Ctrl + Alt + Shift + F11";
                menu.PerformLayout();
                Equal(true,first.Height>=32);
                Equal(true,menu.Region != null && !menu.Region.IsVisible(0,0));
                Equal(true,menu.Region.IsVisible(menu.Width/2,menu.Height/2));
                Equal(true,menu.Items[3].Bounds.Bottom<=menu.Height-3);
            }
        }

        static void TestDoubleClickFromCleanSettingsStartsExactlyOneSelection()
        {
            int selections=0;
            using (var app=new Tray("unused",new CatalogStub(),delegate(out Rectangle area) {
                area=Rectangle.Empty;
                selections++;
                return null;
            }))
            {
                typeof(Tray).GetField("settings",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(app,Config());
                var icon=TrayField<NotifyIcon>(app,"tray");
                var panel=new SettingsWindow(Config(),s=>{});
                var field=typeof(Tray).GetField("editor",BindingFlags.Instance|BindingFlags.NonPublic);
                field.SetValue(app,panel);
                panel.View.Closed+=delegate { field.SetValue(app,null); };
                var model=Field<System.Windows.Controls.TextBox>(panel.View,"Model");
                model.Text="draft";
                TrayMouse(icon,0x201,0x202,0x203,0x202);
                Equal(0,selections);
                Equal("draft",model.Text);
                model.Text="demo-vision";
                TrayMouse(icon,0x201,0x202,0x203,0x202);
                Equal(1,selections);
                Equal(null,field.GetValue(app));
                Equal(false,TrayField<Timer>(app,"singleClick").Enabled);
            }
        }

        static void TestTrayDoubleClickOrRightClickCancelsPendingOpen()
        {
            using (var app=new Tray("unused",new CatalogStub()))
            {
                var icon=TrayField<NotifyIcon>(app,"tray");
                var state=TrayField<TrayState>(app,"state");
                var pending=TrayField<Timer>(app,"singleClick");
                Equal(false,pending.Enabled);
                TrayMouse(icon,0x204);
                Equal(false,pending.Enabled);
                TrayMouse(icon,0x201,0x202);
                Equal(true,pending.Enabled);
                TrayMouse(icon,0x204);
                Equal(false,pending.Enabled);
                TrayMouse(icon,0x201,0x202);
                // Exercise the double-click path with the selection guard held; never read screen pixels.
                Equal(true,state.BeginSelection(Config()));
                TrayMouse(icon,0x203,0x202);
                Equal(false,pending.Enabled);
                Equal(null,TrayField<SettingsWindow>(app,"editor"));
                state.EndSelection();
            }
        }

        static void TestTrayMenuRowsRemainUsableAtDifferentScales()
        {
            if (SystemInformation.HighContrast) return;
            using (var menu=new TrayMenu())
            {
                foreach (int dpi in new[] { 96,120,144,192 })
                {
                    menu.Explain.ShortcutKeyDisplayString="Ctrl + Alt + Shift + F11";
                    menu.Fit(dpi);
                    menu.PerformLayout();
                    int bottom=0;
                    foreach (ToolStripItem item in menu.Items)
                    {
                        bool action=!(item is ToolStripSeparator);
                        if (item.Bounds.Top<bottom || item.Bounds.Bottom>menu.Height-3 ||
                            (action && (item.Height<32*dpi/96 || item.Bounds.Left<3 || item.Bounds.Right>menu.Width-3)))
                        {
                            Console.WriteLine("Layout: "+dpi+" dpi; menu="+menu.Size+"; item="+item.Bounds+"; previous="+bottom);
                            throw new Exception();
                        }
                        bottom=item.Bounds.Bottom;
                    }
                    using (var image=DrawTrayMenu(menu))
                    {
                        var first=menu.Explain.Bounds;
                        var middle=menu.SettingsItem.Bounds;
                        var hover=image.GetPixel(first.Left+first.Width/2,first.Top+first.Height/2);
                        Equal(true,hover.G>225 && hover.R<240);
                        Equal(true,image.GetPixel(middle.Left+middle.Width/2,middle.Top+middle.Height/2).R>245);
                    }
                }
            }
        }

        static Bitmap DrawTrayMenu(TrayMenu menu)
        {
            menu.Explain.Select();
            var image=new Bitmap(menu.Width,menu.Height,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            menu.DrawToBitmap(image,menu.ClientRectangle);
            return image;
        }

        static System.Windows.Media.Imaging.BitmapSource TrayMenuExample(string dir)
        {
            using (var menu=new TrayMenu())
            {
                menu.Explain.ShortcutKeyDisplayString="Alt + Q";
                menu.Fit(192);
                using (var image=DrawTrayMenu(menu))
                {
                    string path=Path.Combine(dir,"tray.png");
                    using (var g=Graphics.FromImage(image))
                    {
                        g.SetClip(menu.Region,System.Drawing.Drawing2D.CombineMode.Exclude);
                        g.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                        g.FillRectangle(Brushes.Transparent,menu.ClientRectangle);
                    }
                    image.SetResolution(192,192);
                    image.Save(path,System.Drawing.Imaging.ImageFormat.Png);
                    using (var input=File.OpenRead(path))
                        return System.Windows.Media.Imaging.BitmapFrame.Create(input,System.Windows.Media.Imaging.BitmapCreateOptions.None,
                            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                }
            }
        }
    }
}
