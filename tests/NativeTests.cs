using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace HuaZhi
{
    static partial class Checks
    {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Bounds rect);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [StructLayout(LayoutKind.Sequential)] struct Bounds
        {
            public int Left, Top, Right, Bottom;
        }

        // A separate cold process: no WPF windows or network requests before measuring tray idle time.
        static void idle()
        {
            Forms.Application.EnableVisualStyles();
            Forms.Application.SetCompatibleTextRenderingDefault(false);
            string scratch = Path.Combine(Path.GetTempPath(), "HuaZhi-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(scratch, "settings.dat");
            try
            {
                Config().Edit(Service, "demo-vision", "Ctrl+Alt+Shift+F10", false, "").Save(path);
                File.WriteAllText(Path.Combine(scratch,"last-version.txt"),ReleaseInfo.Current.ToString());
                var baseline = File.ReadAllBytes(path);
                var update = new CatalogStub { Reply=()=>ReleaseRedirect("v"+ReleaseInfo.Current) };
                using (var tray = new Tray(path,update))
                using (var process = Process.GetCurrentProcess())
                using (var measure = new Forms.Timer { Interval = 2000 })
                {
                    var elapsed = new Stopwatch();
                    TimeSpan cpu = TimeSpan.Zero;
                    EventHandler start = null;
                    start = delegate {
                        Forms.Application.Idle -= start;
                        cpu = process.TotalProcessorTime;
                        elapsed.Start();
                        measure.Start();
                    };
                    Forms.Application.Idle += start;
                    measure.Tick += delegate {
                        measure.Stop();
                        elapsed.Stop();
                        process.Refresh();
                        Console.WriteLine("Tray idle: {0:F1} MiB working set, {1:F1} MiB private bytes, {2:F1} ms CPU / {3} ms elapsed",
                            process.WorkingSet64 / 1048576.0, process.PrivateMemorySize64 / 1048576.0,
                            (process.TotalProcessorTime - cpu).TotalMilliseconds, elapsed.ElapsedMilliseconds);
                        tray.ExitThread();
                    };
                    Forms.Application.Run(tray);
                    using (var other = new Hotkeys()) other.Apply("Ctrl+Alt+Shift+F10", delegate {});
                    Equal(true, elapsed.ElapsedMilliseconds >= 1900);
                    Equal(1,update.Calls);
                    Equal(null,update.Auth);
                    Equal(System.Net.Http.HttpMethod.Head,update.Method);
                    Equal(false,System.Linq.Enumerable.Any(AppDomain.CurrentDomain.GetAssemblies(),a=>a.GetName().Name=="PresentationFramework"));
                    Equal(true, System.Linq.Enumerable.SequenceEqual(baseline, File.ReadAllBytes(path)));
                }
            }
            finally { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); }
        }

        // Exercise the real tray startup with a profile that does not exist. Do not touch user settings.
        static void fresh()
        {
            Forms.Application.EnableVisualStyles();
            Forms.Application.SetCompatibleTextRenderingDefault(false);
            string path = Path.Combine(Path.GetTempPath(),"HuaZhi-" + Guid.NewGuid().ToString("N"),"settings.dat");
            bool shown = false, empty = false, offered = false;
            var release = new CatalogStub();
            release.Reply=()=> release.Method == System.Net.Http.HttpMethod.Head ? ReleaseRedirect("v1.10.0") : JsonResult(Metadata(new byte[123]));
            using (var tray = new Tray(path,release))
            using (var guard = new Forms.Timer { Interval = 5000 })
            {
                EventHandler ready = null;
                ready = delegate {
                    Forms.Application.Idle -= ready;
                    var editor = (SettingsWindow)typeof(Tray).GetField("editor", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(tray);
                    if (editor != null)
                    {
                        var w = editor.View;
                        shown = w.IsVisible && Field<TextBox>(w,"Address").IsVisible && Field<TextBox>(w,"Model").IsVisible && Field<PasswordBox>(w,"Password").IsVisible;
                        empty = Field<TextBox>(w,"Address").Text == "" && Field<TextBox>(w,"Model").Text == "" && Field<PasswordBox>(w,"Password").Password == "" && Field<CheckBox>(w,"Think").IsChecked == false && Field<CheckBox>(w,"SmartSearch").IsChecked == false;
                        PumpUntil(()=>Field<Button>(w,"Release").IsVisible);
                        offered=Field<TextBlock>(w,"UpdateStatus").Text.Contains("1.10.0") && release.Calls==2;
                        Click(w,"DismissUpdate");
                        w.Close();
                    }
                    tray.ExitThread();
                };
                guard.Tick += delegate { tray.ExitThread(); };
                Forms.Application.Idle += ready;
                guard.Start();
                try { Forms.Application.Run(tray); }
                finally { Forms.Application.Idle -= ready; }
            }
            Equal(true,shown && empty && offered);
            Equal(false,File.Exists(path));
            Equal(false,File.Exists(Path.Combine(Path.GetDirectoryName(path),"last-version.txt")));
            Console.WriteLine("First run: blank fields, automatic update offer dismissed without downloading or creating a profile.");
        }

        static void upgrade()
        {
            Forms.Application.EnableVisualStyles();
            string dir = Path.Combine(Path.GetTempPath(),"HuaZhi-"+Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir,"settings.dat");
            try
            {
                Config().Edit(Service,"demo-vision","Ctrl+Alt+Shift+F10",false,"").Save(path);
                var before=File.ReadAllBytes(path);
                File.WriteAllText(Path.Combine(dir,"last-version.txt"),"1.4.0");
                for (int i=0;i<2;i++)
                {
                    bool shown=false, started=false;
                    // A terminated WinForms/WPF message loop must not be reused for the next launch.
                    var thread = new System.Threading.Thread(() => {
                        using (var tray = new Tray(path,new CatalogStub()))
                        using (var guard = new Forms.Timer { Interval=5000 })
                        {
                            EventHandler ready = null;
                            ready = delegate {
                                Forms.Application.Idle -= ready;
                                started = true;
                                var notes = (WhatsNewWindow)typeof(Tray).GetField("notes",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(tray);
                                shown = notes != null && notes.View.IsVisible;
                                if (shown) Click(notes.View,"GotIt");
                                tray.ExitThread();
                            };
                            Forms.Application.Idle += ready;
                            guard.Tick += delegate { tray.ExitThread(); };
                            guard.Start();
                            try { Forms.Application.Run(tray); }
                            finally { Forms.Application.Idle -= ready; }
                        }
                    });
                    thread.SetApartmentState(System.Threading.ApartmentState.STA);
                    thread.IsBackground=true;
                    thread.Start();
                    Equal(true,thread.Join(9000));
                    Equal(true,started);
                    Equal(i==0,shown);
                    Equal(true,System.Linq.Enumerable.SequenceEqual(before,File.ReadAllBytes(path)));
                }
                Console.WriteLine("Upgrade: notes shown once; settings untouched on both launches.");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }

        // Synthetic surfaces only. Neither rendering nor cursor tests call the capture entry point.
        static void TestOverlayAtRestHasNoTopBanner()
        {
            var bounds = Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds;
            bounds = new Rectangle(bounds.Left + (bounds.Width - 900) / 2, bounds.Top, 900, 200);
            using (var source = new Bitmap(bounds.Width, bounds.Height))
            using (var output = new Bitmap(bounds.Width, bounds.Height))
            using (var form = new Selection(source, bounds))
            {
                using (var g = Graphics.FromImage(source)) g.Clear(Color.White);
                form.DrawToBitmap(output, form.ClientRectangle);
                var reference = output.GetPixel(10, 10).ToArgb();
                Equal(true, output.GetPixel(10, 10).R > 195 && output.GetPixel(10, 10).R < 235);
                for (int y = 0; y < 190; y += 4) for (int x = 0; x < 900; x += 4)
                    Equal(reference, output.GetPixel(x,y).ToArgb());
            }
        }

        static void TestCompactAimHasAPreciseCenter()
        {
            using (var bitmap = new Bitmap(300, 180))
            using (var form = new Selection(bitmap, new Rectangle(0,0,300,180)))
            {
                var cursor = form.Cursor;
                Equal(false, cursor == Forms.Cursors.Cross);
                Equal(cursor.Size.Width / 2, cursor.HotSpot.X);
                Equal(cursor.Size.Height / 2, cursor.HotSpot.Y);
                using (var ink = Graphics.FromImage(bitmap))
                {
                    ink.Clear(Color.White);
                    cursor.Draw(ink, new Rectangle(Point.Empty, cursor.Size));
                    var center = bitmap.GetPixel(cursor.HotSpot.X, cursor.HotSpot.Y);
                    Equal(true, center.G > center.R + 30);
                }
            }
        }

        static void TestBufferedOverlayHasNoSeamOrOffsetAcrossTiles()
        {
            var bounds = new Rectangle(-120,0,1278,660);
            var selected = new Rectangle(810,370,428,261);
            using (var source = new Bitmap(bounds.Width,bounds.Height))
            using (var output = new Bitmap(bounds.Width,bounds.Height))
            using (var form = new Selection(source, bounds))
            {
                using (var g = Graphics.FromImage(source)) g.Clear(Color.White);
                source.SetPixel(1024,512,Color.OrangeRed);
                var absolute = selected;
                absolute.Offset(bounds.Location);
                typeof(Selection).GetField("box", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form,absolute);
                form.DrawToBitmap(output,form.ClientRectangle);
                Equal(Color.OrangeRed.ToArgb(),output.GetPixel(1024,512).ToArgb());
                foreach (int x in new[] { 1023,1024,1025,1170 })
                {
                    Equal(output.GetPixel(10,100).ToArgb(),output.GetPixel(x,100).ToArgb());
                    Equal(Color.White.ToArgb(),output.GetPixel(x,511).ToArgb());
                    Equal(Color.White.ToArgb(),output.GetPixel(x,513).ToArgb());
                }
                Equal(output.GetPixel(20,20).ToArgb(),output.GetPixel(20,512).ToArgb());
            }
        }

        // Explicit -WindowTest only. These messages target only synthetic forms owned by this process.
        static Rectangle DragFixture(bool cancel)
        {
            var work = Forms.Screen.PrimaryScreen.WorkingArea;
            var bounds = new Rectangle(work.Left + 24, work.Top + 24, 520, 340);
            using (var image = new Bitmap(bounds.Width, bounds.Height))
            using (var form = new Selection(image, bounds))
            using (var guard = new Forms.Timer { Interval = 4000 })
            {
                using (var g = Graphics.FromImage(image)) g.Clear(Color.LightGray);
                guard.Tick += delegate { form.Close(); };
                guard.Start();
                form.MouseDown += (s,e) => Console.WriteLine("Pressed " + e.Location);
                form.MouseUp += (s,e) => Console.WriteLine("Released " + e.Location);
                form.Shown += delegate { form.BeginInvoke(new Action(() => {
                    Console.WriteLine("Focus=" + form.ContainsFocus + " BoundsMatch=" + (form.RectangleToScreen(form.ClientRectangle) == bounds));
                    SendMessage(form.Handle, 0x201, (IntPtr)1, (IntPtr)(70 * 65536 + 40));
                    SendMessage(form.Handle, 0x200, (IntPtr)1, (IntPtr)(190 * 65536 + 270));
                    if (cancel) SendMessage(form.Handle, 0x204, (IntPtr)2, (IntPtr)(190 * 65536 + 270));
                    else SendMessage(form.Handle, 0x202, IntPtr.Zero, (IntPtr)(190 * 65536 + 270));
                })); };
                var result = form.ShowDialog();
                Console.WriteLine("Native overlay: " + result);
                Equal(cancel ? Forms.DialogResult.Cancel : Forms.DialogResult.OK, result);
                var selection = (Rectangle)typeof(Selection).GetField("box", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                if (cancel) { Equal(true, selection.IsEmpty); return selection; }
                Equal(new Rectangle(bounds.X + 40, bounds.Y + 70, 230, 120), selection);
                using (var cropped = RegionMath.Crop(image, bounds, selection)) Equal(Color.LightGray.ToArgb(), cropped.GetPixel(0, 0).ToArgb());
                return selection;
            }
        }

        static void windows()
        {
            Forms.Application.EnableVisualStyles();
            var selection = DragFixture(false);
            DragFixture(true);
            CheckKeptSelection(selection);
            linkedPanel();
            panelDisplayFit();
            transcript();
            transcriptSources();
            transcriptScrolling();
            ReadAndQuoteInWindow();
            focusAtCompletion();
            contextKeyboard();
            bool customChecked = false;
            foreach (int key in new[] { 27, 13, 13 })
            {
                string submitted = null;
                bool closed = false;
                var prompt = new QuestionWindow(new Bitmap(selection.Width, selection.Height), (cut, text, retained, web) => {
                    cut.Dispose();
                    retained.Dispose();
                    submitted = text;
                });
                var input = Field<TextBox>(prompt.View, "Input");
                prompt.View.Closed += delegate { closed = true; };
                prompt.ShowSelection(selection);
                var preview = prompt.Preview;
                IntPtr previewHwnd = preview.Handle;
                try
                {
                    PumpUntil(() => input.IsKeyboardFocused);
                    Equal(true, prompt.View.ActualHeight <= 64);
                    if (key == 13 && customChecked) input.Text = "区分两个定义";
                    var handle = new WindowInteropHelper(prompt.View).Handle;
                    Equal(null, submitted);
                    PostMessage(handle, 0x100, (IntPtr)key, (IntPtr)1);
                    PostMessage(handle, 0x101, (IntPtr)key, (IntPtr)1);
                    PumpUntil(() => closed);
                    Equal(true,preview.IsDisposed);
                    Equal(false,IsWindow(previewHwnd));
                    Equal(false,IsWindow(handle));
                    Equal(key == 27 ? null : customChecked ? "区分两个定义" : Conversation.Intro, submitted);
                    if (key == 13) customChecked = true;
                }
                finally { if (!closed) prompt.View.Close(); }
            }
            Console.WriteLine("Input focus, Esc, empty Enter and typed Enter verified.");
            using (var chat = new Chat(new EndpointStub()))
            {
                var answer = new AnswerWindow(Config(), chat, () => {});
                answer.ShowNear(selection);
                try
                {
                    answer.Begin(new Bitmap(selection.Width, selection.Height));
                    WaitForAnswer(answer.View);
                    var work = Forms.Screen.FromRectangle(selection).WorkingArea;
                    Bounds rc;
                    Equal(true, GetWindowRect(new WindowInteropHelper(answer.View).Handle, out rc));
                    var actual = Rectangle.FromLTRB(rc.Left, rc.Top, rc.Right, rc.Bottom);
                    Console.WriteLine("Answer bounds: " + actual);
                    Equal(true, work.Contains(actual));
                    Equal(false, actual.IntersectsWith(selection));
                }
                finally { answer.View.Close(); }
            }
            CheckSettingsActions();
            heldPickerEscape();
            heldPickerEnter();
            heldPickerOverlap();
            CheckSettingsKeyEntry();
            CheckShortcutActions();
            heldFetch();
            var editor = new SettingsWindow(new Settings(), s => {});
            editor.ShowNear(null);
            try
            {
                var hwnd = new WindowInteropHelper(editor.View).Handle;
                var work = Forms.Screen.FromHandle(hwnd).WorkingArea;
                Field<Expander>(editor.View, "Advanced").IsExpanded = true;
                editor.View.UpdateLayout();
                editor.View.Dispatcher.Invoke(delegate {}, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Bounds rc;
                Equal(true, GetWindowRect(hwnd, out rc));
                var actual = Rectangle.FromLTRB(rc.Left, rc.Top, rc.Right, rc.Bottom);
                Console.WriteLine("Expanded settings fits screen: " + work.Contains(actual));
                Equal(true, work.Contains(actual));
            }
            finally { editor.View.Close(); }
        }

        static void ReadAndQuoteInWindow()
        {
            string body=string.Join("\n",System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(1,48),n=>"**任务"+n+"** 已进入打印队列。"));
            using (var stream=new PausedAnswerStream(ResponseDelta(body),ResponseDelta("\n最后一行。")+ResponseEnd))
            {
                var http=new EndpointStub { Reply=n=>n==1 ? StreamReply(stream) : StreamResult(ResponseDelta("后提交的文件要等待。")+ResponseEnd) };
                using (var chat=new Chat(http))
                {
                    var panel=new AnswerWindow(Responses(),chat,()=>{});
                    var w=panel.View;
                    var output=Field<RichTextBox>(w,"Output");
                    var question=Field<TextBox>(w,"Question");
                    try
                    {
                        panel.ShowNear(new Rectangle(36,42,120,45));
                        panel.Begin(new Bitmap(120,45));
                        PumpUntil(()=>TranscriptText(w).Contains("任务48") && output.ExtentHeight>900);
                        output.ScrollToVerticalOffset(ReadingTop(output,"任务21")-3);
                        PumpUntil(()=>Math.Abs(ReadingTop(output,"任务21")-3)<3);
                        double top=ReadingTop(output,"任务21");
                        stream.Resume();
                        WaitForAnswer(w);
                        w.Dispatcher.Invoke(delegate {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        Equal(true,Math.Abs(ReadingTop(output,"任务21")-top)<4);
                        output.Focus();
                        SelectWords(w,"任务21");
                        QuoteButton(w).Focus();
                        Click(w,"Quote");
                        PumpUntil(()=>question.IsKeyboardFocused);
                        Equal("任务21",DraftExcerpt(w));
                        Equal(1,http.Calls);
                        question.Text="它为什么要等待？";
                        var handle=new WindowInteropHelper(w).Handle;
                        PostMessage(handle,0x0100,(IntPtr)13,(IntPtr)1);
                        PostMessage(handle,0x0101,(IntPtr)13,(IntPtr)0xc0000001L);
                        PumpUntil(()=>http.Calls==2);
                        WaitForAnswer(w);
                        Equal("任务21",QuotedLiteral(LastUserQuestion(http.Request)));
                        Equal(true,LastUserQuestion(http.Request).Contains("它为什么要等待？"));
                        Equal("",DraftExcerpt(w));
                        Console.WriteLine("Native reading: line 21 retained; custom quote, focus and Enter verified.");
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void focusAtCompletion()
        {
            using (var stream=new PausedAnswerStream(ResponseDelta("打印队列。"),ResponseEnd))
            {
                var http=new EndpointStub { Reply=n=>n==1 ? StreamReply(stream) : StreamResult(ResponseDelta("意外的请求")+ResponseEnd) };
                using (var chat=new Chat(http))
                {
                    var panel=new AnswerWindow(Responses(),chat,()=>{});
                    var w=panel.View;
                    try
                    {
                        panel.ShowNear(new Rectangle(36,42,120,45));
                        panel.Begin(new Bitmap(34,25));
                        var pin=Field<Button>(w,"Pin");
                        var question=Field<TextBox>(w,"Question");
                        PumpUntil(()=>question.IsKeyboardFocused && TranscriptText(w).Contains("打印队列"));
                        question.Text="还没写完的草稿";
                        pin.Focus();
                        PumpUntil(()=>pin.IsKeyboardFocused);
                        stream.Resume();
                        WaitForAnswer(w);
                        Console.WriteLine("Reply finished: pin focus={0}, draft focus={1}.",pin.IsKeyboardFocused,question.IsKeyboardFocused);
                        Equal(true,pin.IsKeyboardFocused);
                        var handle=new WindowInteropHelper(w).Handle;
                        PostMessage(handle,0x100,(IntPtr)13,(IntPtr)1);
                        PostMessage(handle,0x101,(IntPtr)13,(IntPtr)0xc0000001L);
                        PumpUntil(()=>w.Topmost || http.Calls>1);
                        Equal(true,w.Topmost);
                        Equal(1,http.Calls);
                        Equal("还没写完的草稿",question.Text);
                        Console.WriteLine("Answer completion: Enter activates the focused pin and preserves the draft.");
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void heldPickerEnter() { CheckHeldPickerKey(13); }
        static void heldPickerEscape() { CheckHeldPickerKey(27); }

        static void heldPickerOverlap()
        {
            var stub=new CatalogStub { Reply=()=>JsonResult(ModelData) };
            Settings saved=null;
            var editor=new SettingsWindow(Config(),s=>saved=s,new SettingsClient(stub));
            editor.ShowNear(null);
            var w=editor.View;
            try
            {
                var hwnd=new WindowInteropHelper(w).Handle;
                var model=Field<TextBox>(w,"Model");
                model.Text="manual-draft";
                Click(w,"FetchModels");
                var filter=Field<TextBox>(w,"Filter");
                PumpUntil(()=>filter.IsKeyboardFocused);
                filter.Text="no-matching-item";
                Equal(0,Field<ListBox>(w,"ModelList").Items.Count);
                int released=0;
                w.AddHandler(System.Windows.Input.Keyboard.PreviewKeyUpEvent,new System.Windows.Input.KeyEventHandler((s,e)=>released++),true);
                PostMessage(hwnd,0x100,(IntPtr)13,(IntPtr)1);
                PostMessage(hwnd,0x100,(IntPtr)27,(IntPtr)1);
                PostMessage(hwnd,0x101,(IntPtr)27,(IntPtr)0xc0000001L);
                PostMessage(hwnd,0x100,(IntPtr)13,(IntPtr)0x40000001);
                PostMessage(hwnd,0x101,(IntPtr)13,(IntPtr)0xc0000001L);
                PumpUntil(()=>released==2 || !w.IsVisible);
                Console.WriteLine("Overlapping picker keys: visible={0}, saved={1}, releases={2}.",w.IsVisible,saved!=null,released);
                Equal(true,w.IsVisible && model.IsKeyboardFocused);
                Equal(null,saved);
                Equal("manual-draft",model.Text);
                PostMessage(hwnd,0x100,(IntPtr)13,(IntPtr)1);
                PostMessage(hwnd,0x101,(IntPtr)13,(IntPtr)0xc0000001L);
                PumpUntil(()=>!w.IsVisible);
                Equal("manual-draft",saved.Model);
            }
            finally { if (w.IsVisible) w.Close(); }
        }

        static void CheckHeldPickerKey(int key)
        {
            var stub=new CatalogStub { Reply=()=>JsonResult(ModelData) };
            Settings saved=null;
            var editor=new SettingsWindow(Config(),s=>saved=s,new SettingsClient(stub));
            editor.ShowNear(null);
            var w=editor.View;
            try
            {
                var hwnd=new WindowInteropHelper(w).Handle;
                var model=Field<TextBox>(w,"Model");
                model.Text="my-draft";
                Click(w,"FetchModels");
                var filter=Field<TextBox>(w,"Filter");
                PumpUntil(()=>filter.IsKeyboardFocused);
                filter.Text="mini";
                bool released=false;
                w.AddHandler(System.Windows.Input.Keyboard.PreviewKeyUpEvent,new System.Windows.Input.KeyEventHandler((s,e)=>released=true),true);
                PostMessage(hwnd,0x100,(IntPtr)key,(IntPtr)1);
                PostMessage(hwnd,0x100,(IntPtr)key,(IntPtr)0x40000001);
                PostMessage(hwnd,0x101,(IntPtr)key,(IntPtr)0xc0000001L);
                PumpUntil(()=>released || !w.IsVisible);
                Console.WriteLine("Held key {0}: window visible={1}, saved={2}, released={3}.",key,w.IsVisible,saved!=null,released);
                Equal(true,w.IsVisible);
                Equal(null,saved);
                Equal(false,Field<Grid>(w,"Picker").IsVisible);
                Equal(key==13 ? "demo-vision-mini" : "my-draft",model.Text);
                Equal(true,model.IsKeyboardFocused);
                PostMessage(hwnd,0x100,(IntPtr)key,(IntPtr)1);
                PostMessage(hwnd,0x101,(IntPtr)key,(IntPtr)0xc0000001L);
                PumpUntil(()=>!w.IsVisible);
                Equal(key==13,saved!=null);
                if (saved!=null) Equal("demo-vision-mini",saved.Model);
                Equal(1,stub.Calls);
                Console.WriteLine("Model picker: held {0} handled once; fresh press accepted.",key==13 ? "Enter" : "Escape");
            }
            finally { if (w.IsVisible) w.Close(); }
        }

        static void heldFetch()
        {
            var pending=new PendingRead();
            var stub=new CatalogStub { Reply=()=>new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK) {
                Content=new System.Net.Http.StreamContent(pending) } };
            var panel=new SettingsWindow(Config(),s=>{},new SettingsClient(stub));
            panel.ShowNear(null);
            var w=panel.View;
            try
            {
                var hwnd=new WindowInteropHelper(w).Handle;
                var fetch=Field<Button>(w,"FetchModels");
                var check=Field<Button>(w,"CheckUpdate");
                int released=0;
                w.PreviewKeyUp+=(s,e)=>{ if (e.Key==System.Windows.Input.Key.Enter) released++; };
                fetch.Focus();
                PumpUntil(()=>fetch.IsKeyboardFocused);
                PostMessage(hwnd,0x100,(IntPtr)13,(IntPtr)1);
                PumpUntil(()=>pending.Started.IsSet);
                PostMessage(hwnd,0x100,(IntPtr)13,(IntPtr)0x40000001);
                PostMessage(hwnd,0x101,(IntPtr)13,(IntPtr)0xc0000001L);
                PumpUntil(()=>released==1);
                Equal(false,check.IsEnabled);
                Equal(false,pending.Released);
                Equal(1,stub.Calls);
                PostMessage(hwnd,0x100,(IntPtr)13,(IntPtr)1);
                PostMessage(hwnd,0x101,(IntPtr)13,(IntPtr)0xc0000001L);
                PumpUntil(()=>released==2 && pending.Released && check.IsEnabled);
                Equal(1,stub.Calls);
                Console.WriteLine("Model lookup: held Enter sent once, next press cancelled.");
            }
            finally { w.Close(); }
        }

        static void CheckShortcutActions()
        {
            Settings saved=null;
            var editor=new SettingsWindow(Config(),s=>saved=s);
            editor.ShowNear(null);
            var w=editor.View;
            try
            {
                var handle=new WindowInteropHelper(w).Handle;
                var record=Field<Button>(w,"RecordShortcut");
                var save=Field<Button>(w,"Save");
                record.Focus();
                PumpUntil(()=>record.IsKeyboardFocused);
                PostMessage(handle,0x100,(IntPtr)13,(IntPtr)1);
                PostMessage(handle,0x101,(IntPtr)13,(IntPtr)1);
                PumpUntil(()=>!save.IsEnabled);
                Equal(null,saved);
                PostMessage(handle,0x100,(IntPtr)27,(IntPtr)1);
                PostMessage(handle,0x100,(IntPtr)27,(IntPtr)0x40000001);
                PostMessage(handle,0x101,(IntPtr)27,(IntPtr)1);
                PumpUntil(()=>save.IsEnabled);
                Equal(true,w.IsVisible);
                Equal("Alt + Q",Caps(w));
                StartRecording(w);
                Field<TextBox>(w,"Model").Focus();
                PumpUntil(()=>save.IsEnabled);
                Equal("Alt + Q",Caps(w));
                StartRecording(w);
                // WM_SYSKEYDOWN/UP directed only to our HWND (Alt + K, with context and scan codes).
                PostMessage(handle,0x104,(IntPtr)0x12,(IntPtr)0x20380001);
                PostMessage(handle,0x104,(IntPtr)0x4b,(IntPtr)0x20250001);
                PostMessage(handle,0x105,(IntPtr)0x4b,(IntPtr)0xe0250001L);
                PostMessage(handle,0x105,(IntPtr)0x12,(IntPtr)0xc0380001L);
                PumpUntil(()=>save.IsEnabled);
                Equal("Alt + K",Caps(w));
                Equal(false,editor.CloseForSelection());
                Equal(true,w.IsVisible);
                Equal(null,saved);
                Click(w,"Save");
                Equal("Alt + K",saved.Hotkey);
                Console.WriteLine("Shortcut: keyboard start, held Escape, focus loss, Alt+K, draft and save verified.");
            }
            finally { if (w.IsVisible) w.Close(); }
        }

        static void CheckSettingsActions()
        {
            var stub=new CatalogStub { Reply=()=>JsonResult(ModelData) };
            bool saved=false;
            var editor=new SettingsWindow(Config(),s=>saved=true,new SettingsClient(stub));
            editor.ShowNear(null);
            var w=editor.View;
            try
            {
                var handle=new WindowInteropHelper(w).Handle;
                Click(w,"Version");
                PumpUntil(()=>w.OwnedWindows.Count==1);
                Click(w.OwnedWindows[0],"GotIt");
                PumpUntil(()=>w.OwnedWindows.Count==0);
                Equal(0,stub.Calls);
                var format=Field<ComboBox>(w,"Format");
                format.Focus();
                format.IsDropDownOpen=true;
                PumpUntil(()=>((ComboBoxItem)format.Items[1]).IsVisible);
                format.SelectedIndex=1;
                format.IsDropDownOpen=false;
                foreach (int key in new[] { 27,13 })
                {
                    Click(w,"FetchModels");
                    var filter=Field<TextBox>(w,"Filter");
                    PumpUntil(()=>filter.IsKeyboardFocused);
                    filter.Text="mini";
                    PostMessage(handle,0x100,(IntPtr)key,(IntPtr)1);
                    PostMessage(handle,0x101,(IntPtr)key,(IntPtr)1);
                    PumpUntil(()=>!Field<System.Windows.Controls.Grid>(w,"Picker").IsVisible);
                    Equal(true,w.IsVisible);
                    Equal(false,saved);
                    Equal(key==13 ? "demo-vision-mini" : "demo-vision",Field<TextBox>(w,"Model").Text);
                }
                Console.WriteLine("Settings: notes, format dropdown, filter focus, Esc and Enter verified.");
            }
            finally { w.Close(); }
        }

        static void CheckSettingsKeyEntry()
        {
            const string newService="https://other.invalid/v1", newModel="new-vision", newKey="replacement-test-key";
            var stub=new CatalogStub { Reply=()=>JsonResult(ModelData) };
            Settings saved=null;
            bool requested=false;
            var editor=new SettingsWindow(Config(),s=>saved=s,new SettingsClient(stub));
            editor.RequestingModels+=()=>requested=true;
            editor.ShowNear(null);
            var w=editor.View;
            try
            {
                var handle=new WindowInteropHelper(w).Handle;
                var password=Field<PasswordBox>(w,"Password");
                var mask=Field<TextBlock>(w,"KeyMask");
                var hint=Field<TextBlock>(w,"KeyHint");
                Equal(true,mask != null && mask.IsVisible && mask.Text == new string(password.PasswordChar,Fake.Length));
                Equal(false,hint.IsVisible);
                Equal("",password.Password);
                password.Focus();
                PumpUntil(()=>password.IsKeyboardFocused);
                PostMessage(handle,0x100,(IntPtr)8,(IntPtr)1);
                PostMessage(handle,0x101,(IntPtr)8,(IntPtr)0xc0000001L);
                PumpUntil(()=>!mask.IsVisible && hint.IsVisible);
                Click(w,"FetchModels");
                Equal(false,requested);
                Equal(0,stub.Calls);
                Click(w,"Save");
                Equal(null,saved);
                Equal(true,Field<TextBlock>(w,"Error").IsVisible);

                password.Password=newKey;
                Field<TextBox>(w,"Address").Text=newService;
                Field<TextBox>(w,"Model").Text=newModel;
                Click(w,"Save");
                Equal(true,saved != null);
                Equal(newService,saved.Address);
                Equal(newModel,saved.Model);
                Equal(newKey,saved.ResolveKey());
                var reopened=new SettingsWindow(saved,s=>{});
                try
                {
                    reopened.ShowNear(null);
                    var empty=Field<PasswordBox>(reopened.View,"Password");
                    var savedDots=Field<TextBlock>(reopened.View,"KeyMask");
                    Equal(true,savedDots.IsVisible && savedDots.Text==new string(empty.PasswordChar,newKey.Length));
                    Equal("",empty.Password);
                    empty.Focus();
                    PumpUntil(()=>empty.IsKeyboardFocused);
                    IntPtr second=new WindowInteropHelper(reopened.View).Handle;
                    PostMessage(second,0x100,(IntPtr)46,(IntPtr)1);
                    PostMessage(second,0x101,(IntPtr)46,(IntPtr)0xc0000001L);
                    PumpUntil(()=>!savedDots.IsVisible && Field<TextBlock>(reopened.View,"KeyHint").IsVisible);
                    Equal("",savedDots.Text);
                }
                finally { reopened.View.Close(); }
                Console.WriteLine("Settings: masked key cleared with Backspace, empty key blocked, replacement saved for the new service.");
            }
            finally { if (w.IsVisible) w.Close(); }
        }

        static Rectangle WindowBounds(System.Windows.Window view)
        {
            Bounds rc;
            Equal(true, GetWindowRect(new WindowInteropHelper(view).Handle, out rc));
            return Rectangle.FromLTRB(rc.Left,rc.Top,rc.Right,rc.Bottom);
        }

        static void DragPicture(SelectionPreview preview, System.Windows.Window view, int dx, int dy)
        {
            var panel = WindowBounds(view);
            var picture = preview.ImageArea;
            var before = System.Windows.Input.Keyboard.FocusedElement;
            SendMessage(preview.Handle, 0x201, (IntPtr)1, (IntPtr)(28 * 65536 + 50));
            SendMessage(preview.Handle, 0x200, (IntPtr)1, (IntPtr)((28+dy) * 65536 + 50 + dx));
            SendMessage(preview.Handle, 0x202, IntPtr.Zero, (IntPtr)(28 * 65536 + 50));
            picture.Offset(dx,dy);
            panel.Offset(dx,dy);
            Equal(picture,preview.ImageArea);
            Equal(panel,WindowBounds(view));
            Equal(before,System.Windows.Input.Keyboard.FocusedElement);
            Equal(false,preview.Capture);
        }

        static void DragToRightEdge(SelectionPreview preview, System.Windows.Window view)
        {
            var work = Forms.Screen.FromHandle(preview.Handle).WorkingArea;
            int dx = work.Right - preview.Right - 12;
            SendMessage(preview.Handle,0x201,(IntPtr)1,(IntPtr)(28 * 65536 + 50));
            SendMessage(preview.Handle,0x200,(IntPtr)1,(IntPtr)(28 * 65536 + 50 + dx));
            SendMessage(preview.Handle,0x202,IntPtr.Zero,(IntPtr)(28 * 65536 + 50));
            var panel = WindowBounds(view);
            Equal(work.Right - 12,preview.Right);
            Equal(true,work.Contains(panel));
            Equal(true,panel.Right < preview.Left);
        }

        static void CheckKeptSelection(Rectangle area)
        {
            var http = new EndpointStub();
            using (var chat = new Chat(http))
            using (var image = new Bitmap(area.Width,area.Height))
            {
                using (var g = Graphics.FromImage(image)) g.Clear(Color.DarkSalmon);
                string original = RegionMath.Encode(image);
                AnswerWindow answer = null;
                var prompt = new QuestionWindow(image, (cut, text, retained, web) => {
                    answer = new AnswerWindow(Config(), chat, () => {});
                    answer.ShowNear(retained.Bounds,retained);
                    answer.Begin(cut,text);
                });
                prompt.ShowSelection(area);
                var kept = prompt.Preview;
                try
                {
                    PumpUntil(() => Field<TextBox>(prompt.View,"Input").IsKeyboardFocused);
                    Equal(0,http.Calls);
                    Equal(true,kept.Visible);
                    Equal(false,kept.ContainsFocus);
                    Equal(area,kept.ImageArea);
                    DragPicture(kept,prompt.View,52,39);
                    area.Offset(52,39);
                    Equal(0,http.Calls);
                    IntPtr first = kept.Handle;
                    Field<Button>(prompt.View,"Submit").RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                    WaitForAnswer(answer.View);
                    Equal(true,kept.Visible);
                    Equal(first,kept.Handle);
                    Equal(area,kept.ImageArea);
                    Equal(false,WindowBounds(answer.View).IntersectsWith(kept.Bounds));
                    Equal(true,Field<TextBox>(answer.View,"Question").IsKeyboardFocused);
                    var pin = Field<Button>(answer.View,"Pin");
                    pin.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                    Equal(true,kept.TopMost && answer.View.Topmost);
                    DragPicture(kept,answer.View,32,19);
                    DragToRightEdge(kept,answer.View);
                    pin.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                    Equal(false,kept.TopMost || answer.View.Topmost);
                    Equal(1,http.Calls);
                    Equal(true,http.Request.Contains(original));
                    Field<TextBox>(answer.View,"Question").Text = "举例";
                    Field<Button>(answer.View,"Send").RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                    WaitForAnswer(answer.View);
                    Equal(2,http.Calls);
                    Equal(true,kept.Visible);
                    using (var pixels = new Bitmap(kept.Width,kept.Height))
                    {
                        kept.DrawToBitmap(pixels,kept.ClientRectangle);
                        Equal(Color.DarkSalmon.ToArgb(),pixels.GetPixel(40,35).ToArgb());
                    }
                    Field<Button>(answer.View,"Reselect").RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                    Equal(true,kept.IsDisposed);
                    Equal(false,IsWindow(first));
                }
                finally
                {
                    if (prompt.View.IsVisible) prompt.View.Close();
                    if (answer != null && answer.View.IsVisible) answer.View.Close();
                    kept.Dispose();
                }
            }
            Console.WriteLine("Floating image: input and answer followed drag, position survived handoff, released on reselect.");
        }
    }
}
