using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace HuaZhi
{
    static partial class Checks
    {
        const string ModelData = "{\"data\":[{\"id\":\"demo-text\"},{\"id\":\"demo-vision\"},{\"id\":\"demo-vision-mini\"}]}";

        static void Click(Window view,string name)
        {
            Field<Button>(view,name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static void TestFirstSetupListsFiltersAndSavesSelectedProtocol()
        {
            Settings saved = null;
            var stub = new CatalogStub { Reply = () => JsonResult(ModelData) };
            var w = new SettingsWindow(new Settings(),s=>saved=s,new SettingsClient(stub)).View;
            var format = Field<ComboBox>(w,"Format");
            var model = Field<TextBox>(w,"Model");
            Equal(2,format.Items.Count);
            Equal(0,format.SelectedIndex);
            format.SelectedIndex = 1;
            Field<TextBox>(w,"Address").Text = Service;
            Click(w,"FetchModels");
            Equal(0,stub.Calls);
            Field<PasswordBox>(w,"Password").Password = Fake;
            Equal(0,stub.Calls);
            Click(w,"FetchModels");
            var picker = Field<Grid>(w,"Picker");
            PumpUntil(()=>picker.Visibility == Visibility.Visible);
            Equal(1,stub.Calls);
            Equal(Service+"/models",stub.Destination.AbsoluteUri);
            var list = Field<ListBox>(w,"ModelList");
            var filter = Field<TextBox>(w,"Filter");
            Equal(3,list.Items.Count);
            filter.Text = "missing";
            Equal(0,list.Items.Count);
            Equal(false,Field<Button>(w,"Pick").IsEnabled);
            filter.Text = "VISION";
            Equal(2,list.Items.Count);
            list.SelectedIndex = 1;
            var root = Layout(w,320,340);
            Equal(true,list.ActualHeight >= 50);
            Equal(true,Field<Button>(w,"Pick").TranslatePoint(new Point(),root).Y < 310);
            Equal("",model.Text);
            Click(w,"Pick");
            Equal("demo-vision-mini",model.Text);
            Equal(null,saved);
            Equal(Visibility.Collapsed,picker.Visibility);
            Click(w,"Save");
            Equal(ApiFormat.Responses,saved.Format);
            Equal("demo-vision-mini",saved.Model);
            var http = new EndpointStub { Reply = n => StreamResult(ResponseDelta("ok")+ResponseEnd) };
            using (var chat = new Chat(http)) Equal("ok",Send(chat,saved,new Conversation(SampleUri),"q",s=>{}));
            Equal(Service+"/responses",http.Address);
            string dir = Path.Combine(Path.GetTempPath(),"HuaZhi-"+Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir,"settings.dat");
            try
            {
                saved.Save(path);
                var reopened = new SettingsWindow(Settings.Load(path),s=>{});
                try
                {
                    Equal(1,Field<ComboBox>(reopened.View,"Format").SelectedIndex);
                    Equal(Service,Field<TextBox>(reopened.View,"Address").Text);
                    Equal("demo-vision-mini",Field<TextBox>(reopened.View,"Model").Text);
                    Equal(true,reopened.CloseForSelection());
                }
                finally { reopened.View.Close(); }
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }

        static void TestKeyBeforeAddressSurvivesEditingAndModelLookup()
        {
            const string next="https://next.invalid:8443/gateway/v1";
            foreach (var initial in new[] { new Settings(), Config() })
            {
                Settings saved=null;
                var stub=new CatalogStub { Reply=()=>JsonResult(ModelData) };
                var w=new SettingsWindow(initial,s=>saved=s,new SettingsClient(stub)).View;
                try
                {
                    var password=Field<PasswordBox>(w,"Password");
                    var address=Field<TextBox>(w,"Address");
                    password.Password="replacement";
                    address.Clear();
                    foreach (char c in next) address.AppendText(c.ToString());
                    Equal("replacement",password.Password);
                    address.Text=next+"/responses/";
                    Equal("replacement",password.Password);
                    Equal(0,stub.Calls);
                    Click(w,"FetchModels");
                    PumpUntil(()=>Field<Grid>(w,"Picker").Visibility==Visibility.Visible);
                    Equal(1,stub.Calls);
                    Equal(next+"/models",stub.Destination.AbsoluteUri);
                    Equal("Bearer replacement",stub.Auth.ToString());
                    Click(w,"Pick");
                    Click(w,"Save");
                    Equal(next+"/responses",saved.Endpoint.AbsoluteUri);
                    Equal("replacement",saved.ResolveKey());
                    Equal("",password.Password);
                }
                finally { w.Close(); }
            }
        }

        static void TestClearedConnectionFieldsDoNotReuseSavedValues()
        {
            foreach (string name in new[] { "Address", "Model", "Password" })
            {
                Settings saved=null;
                var stub=new CatalogStub();
                var panel=new SettingsWindow(Config(),s=>saved=s,new SettingsClient(stub));
                var w=panel.View;
                try
                {
                    if (name=="Password")
                    {
                        var key=Field<PasswordBox>(w,name);
                        key.Password="replacement";
                        key.Clear();
                    }
                    else Field<TextBox>(w,name).Clear();
                    if (name!="Model")
                    {
                        Click(w,"FetchModels");
                        Equal(Visibility.Visible,Field<TextBlock>(w,"Error").Visibility);
                        Equal(0,stub.Calls);
                    }
                    Click(w,"Save");
                    Equal(null,saved);
                    Equal(Visibility.Visible,Field<TextBlock>(w,"Error").Visibility);
                    Equal(false,panel.CloseForSelection());
                }
                finally { w.Close(); }
            }
        }

        static void TestReplacementFieldsSurvivePastingFullEndpoint()
        {
            Settings saved=null;
            var w=new SettingsWindow(Config(),s=>saved=s).View;
            try
            {
                Field<PasswordBox>(w,"Password").Password="replacement";
                Field<TextBox>(w,"Model").Text="next-vision";
                Field<TextBox>(w,"Address").Text="https://next.invalid/v1/chat/completions";
                Click(w,"Save");
                Equal(true,saved!=null);
                Equal("https://next.invalid/v1",saved.Address);
                Equal("next-vision",saved.Model);
                Equal("replacement",saved.ResolveKey());
            }
            finally { w.Close(); }
        }

        static void TestKeyUsedForModelLookupCannotMoveToAnotherService()
        {
            foreach (string outcome in new[] { "success", "error", "cancel" })
            {
                var pending=new PendingRead();
                var stub=new CatalogStub { Reply=()=>outcome=="cancel" ?
                    new HttpResponseMessage(HttpStatusCode.OK) { Content=new StreamContent(pending) } :
                    JsonResult(ModelData,outcome=="success" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized) };
                int requests=0;
                Settings saved=null;
                var editor=new SettingsWindow(Config(),s=>saved=s,new SettingsClient(stub));
                editor.RequestingModels+=()=>requests++;
                var w=editor.View;
                try
                {
                    var password=Field<PasswordBox>(w,"Password");
                    var address=Field<TextBox>(w,"Address");
                    password.Password="for-first-service";
                    Click(w,"FetchModels");
                    if (outcome=="cancel")
                    {
                        PumpUntil(()=>pending.Started.IsSet);
                        Click(w,"FetchModels");
                        PumpUntil(()=>pending.Released);
                    }
                    else if (outcome=="success")
                    {
                        PumpUntil(()=>Field<Grid>(w,"Picker").Visibility==Visibility.Visible);
                        Click(w,"Back");
                    }
                    else PumpUntil(()=>Field<TextBlock>(w,"Error").Visibility==Visibility.Visible);
                    address.Text=Service+"/responses/";
                    Equal("for-first-service",password.Password);
                    address.Text="https://second.invalid/v1/responses";
                    Click(w,"FetchModels");
                    Equal(1,requests);
                    Equal(1,stub.Calls);
                    Field<TextBox>(w,"Model").Text="second-model";
                    Click(w,"Save");
                    Equal(null,saved);
                    password.Password="for-second-service";
                    Click(w,"Save");
                    Equal("for-second-service",saved.ResolveKey());
                }
                finally { w.Close(); }
            }
        }

        static void TestRestoringQueriedKeyAfterEditKeepsServiceBinding()
        {
            var stub=new CatalogStub { Reply=()=>JsonResult(ModelData) };
            Settings saved=null;
            var editor=new SettingsWindow(Config(),s=>saved=s,new SettingsClient(stub));
            int requests=0;
            editor.RequestingModels+=()=>requests++;
            var w=editor.View;
            try
            {
                var password=Field<PasswordBox>(w,"Password");
                password.Password="first-key";
                Click(w,"FetchModels");
                PumpUntil(()=>Field<Grid>(w,"Picker").Visibility==Visibility.Visible);
                Click(w,"Back");
                password.Password="first-keyx";
                password.Password="first-key";
                Field<TextBox>(w,"Address").Text="https://other.invalid/v1";
                Field<TextBox>(w,"Model").Text="other-vision";
                Click(w,"FetchModels");
                Equal(1,requests);
                password.Password="  first-key  ";
                Click(w,"Save");
                Equal(null,saved);
                password.Password="second-key";
                Click(w,"Save");
                Equal("second-key",saved.ResolveKey());
            }
            finally { w.Close(); }
        }

        static void TestClearingModelSurvivesAddressUndo()
        {
            Settings saved=null;
            var w=new SettingsWindow(Config(),s=>saved=s).View;
            try
            {
                var model=Field<TextBox>(w,"Model");
                var address=Field<TextBox>(w,"Address");
                model.Clear();
                address.Text=Service+"/other";
                address.Text=Service;
                Equal("",model.Text);
                Click(w,"Save");
                Equal(null,saved);
                Equal(Visibility.Visible,Field<TextBlock>(w,"Error").Visibility);
            }
            finally { w.Close(); }
        }

        static void TestFullEndpointSelectsFormatAndUsesOneSuffixForModelsAndChat()
        {
            const string root="https://demo.invalid:8443/gateway/vision/v1";
            foreach (string suffix in new[]{"/responses","/chat/completions"})
            {
                var stub=new CatalogStub { Reply=()=>JsonResult(ModelData) };
                Settings saved=null;
                var w=new SettingsWindow(new Settings(),s=>saved=s,new SettingsClient(stub)).View;
                try
                {
                    var format=Field<ComboBox>(w,"Format");
                    int expected=suffix=="/responses" ? 1 : 0;
                    format.SelectedIndex=1-expected;
                    Field<TextBox>(w,"Address").Text="  "+root+suffix+"/ ";
                    Equal(expected,format.SelectedIndex);
                    var guide=Field<TextBlock>(w,"AddressGuide");
                    Equal(true,guide!=null && guide.Visibility==Visibility.Visible && guide.Text.Contains(suffix));
                    Equal(0,stub.Calls);
                    Field<PasswordBox>(w,"Password").Password=Fake;
                    Click(w,"FetchModels");
                    PumpUntil(()=>Field<Grid>(w,"Picker").Visibility==Visibility.Visible);
                    Equal(root+"/models",stub.Destination.AbsoluteUri);
                    Click(w,"Pick");
                    Click(w,"Save");
                    Equal(root,saved.Address);
                    Equal(root+suffix,saved.Endpoint.AbsoluteUri);
                    Equal(1,stub.Calls);
                }
                finally { w.Close(); }
            }
        }

        static void TestFullEndpointNeverForwardsOldKeyOrGuessesVersionPath()
        {
            var stub=new CatalogStub { Reply=()=>JsonResult(ModelData) };
            Settings saved=null;
            var w=new SettingsWindow(Config(),s=>saved=s,new SettingsClient(stub)).View;
            try
            {
                var address=Field<TextBox>(w,"Address");
                foreach (string input in new[]{"https://other.invalid/responses", Service+"/team/chat/completions",
                    "https://lookalike.invalid/v1/responses", "https://user@other.invalid/chat/completions",
                    Service+"/responses?mode=other", "http://other.invalid/v1/responses"})
                {
                    address.Text=input;
                    Click(w,"FetchModels");
                    Click(w,"Save");
                    Equal(null,saved);
                    Equal(Visibility.Visible,Field<TextBlock>(w,"Error").Visibility);
                    Equal(0,stub.Calls);
                }
                address.Text="https://other.invalid/responses";
                Equal(1,Field<ComboBox>(w,"Format").SelectedIndex);
                Field<ComboBox>(w,"Format").SelectedIndex=0;
                Field<TextBox>(w,"Model").Text="new-model";
                Field<PasswordBox>(w,"Password").Password="different";
                Click(w,"Save");
                Equal("https://other.invalid/chat/completions",saved.Endpoint.AbsoluteUri);
                Equal("different",saved.ResolveKey());
            }
            finally { w.Close(); }
        }

        static void TestEquivalentUrlEditKeepsChosenFormatAndConnectionDraft()
        {
            Settings saved=null;
            var w=new SettingsWindow(new Settings(),s=>saved=s).View;
            try
            {
                var address=Field<TextBox>(w,"Address");
                var format=Field<ComboBox>(w,"Format");
                address.Text=Service+"/responses";
                Equal(1,format.SelectedIndex);
                format.SelectedIndex=0;
                Field<PasswordBox>(w,"Password").Password=Fake;
                Field<TextBox>(w,"Model").Text="my-draft";
                address.Text+="/";
                Equal(0,format.SelectedIndex);
                Equal("my-draft",Field<TextBox>(w,"Model").Text);
                Click(w,"Save");
                Equal(Service+"/chat/completions",saved.Endpoint.AbsoluteUri);
                Equal(Fake,saved.ResolveKey());
            }
            finally { w.Close(); }
        }

        static void TestBaseUrlGuideKeepsCustomPathsOutOfHelpText()
        {
            const string special="https://responses/team/responses/private";
            Settings saved=null;
            var initial=Config(special);
            var w=new SettingsWindow(initial,s=>saved=s).View;
            try
            {
                var guide=Field<TextBlock>(w,"AddressGuide");
                Equal(true,guide!=null && !guide.Text.Contains("private"));
                Equal(special,Field<TextBox>(w,"Address").Text);
                Equal(Visibility.Collapsed,guide.Visibility);
                Field<TextBox>(w,"Address").Text="https://demo.invalid/responses";
                Equal(1,Field<ComboBox>(w,"Format").SelectedIndex);
                Field<TextBox>(w,"Address").Clear();
                Equal(0,Field<ComboBox>(w,"Format").SelectedIndex);
                Field<TextBox>(w,"Address").Text=special;
                Equal("demo-vision",Field<TextBox>(w,"Model").Text);
                Click(w,"Save");
                Equal(special+"/chat/completions",saved.Endpoint.AbsoluteUri);
            }
            finally { w.Close(); }
        }

        static void TestSavedBaseSuffixStaysIntactWhenFormattingChanges()
        {
            foreach (var suffix in new[] { "/responses", "/chat/completions" })
            {
                var existing=Config(Service+suffix);
                Settings saved=null;
                var same=new SettingsWindow(existing,s=>saved=s).View;
                try
                {
                    Field<TextBox>(same,"Address").Text=existing.Address+"/";
                    Click(same,"Save");
                    Equal(true,saved!=null);
                    Equal(existing.Address,saved.Address);
                    Equal(existing.Format,saved.Format);
                    Equal(Fake,saved.ResolveKey());
                }
                finally { same.Close(); }
            }
        }

        static void TestFullUrlWithPrivateComponentsCannotBeSavedOrUsed()
        {
            var stub=new CatalogStub { Reply=()=>JsonResult(ModelData) };
            Settings saved=null;
            var w=new SettingsWindow(Config(),s=>saved=s,new SettingsClient(stub)).View;
            try
            {
                foreach (var text in new[] { "https://name@demo.invalid/v1/responses", Service+"/responses?x=1",
                    Service+"/chat/completions#frag", "http://demo.invalid/v1/responses" })
                {
                    Field<TextBox>(w,"Address").Text=text;
                    Field<PasswordBox>(w,"Password").Password=Fake;
                    Field<TextBox>(w,"Model").Text="test-model";
                    Click(w,"FetchModels");
                    Click(w,"Save");
                    Equal(null,saved);
                    Equal(0,stub.Calls);
                    Equal(Visibility.Visible,Field<TextBlock>(w,"Error").Visibility);
                }
            }
            finally { w.Close(); }
        }

        static void TestListingUsesSavedServiceOrExplicitReplacementAndAllowsTyping()
        {
            Settings saved = null;
            var stub = new CatalogStub { Reply = () => JsonResult(ModelData) };
            var w = new SettingsWindow(Config(),s=>saved=s,new SettingsClient(stub)).View;
            Click(w,"FetchModels");
            PumpUntil(()=>Field<Grid>(w,"Picker").Visibility == Visibility.Visible);
            Equal("Bearer "+Fake,stub.Auth.ToString());
            Click(w,"Back");
            Equal("demo-vision",Field<TextBox>(w,"Model").Text);
            Equal("",Field<PasswordBox>(w,"Password").Password);
            Field<TextBox>(w,"Address").Text="https://new.invalid/v1";
            Click(w,"FetchModels");
            Equal(1,stub.Calls);
            Field<PasswordBox>(w,"Password").Password="replacement";
            stub.Reply = () => JsonResult(Fake,HttpStatusCode.NotFound);
            Click(w,"FetchModels");
            PumpUntil(()=>Field<Button>(w,"CheckUpdate").IsEnabled);
            Equal("Bearer replacement",stub.Auth.ToString());
            Equal("https://new.invalid/v1/models",stub.Destination.AbsoluteUri);
            var error = Field<TextBlock>(w,"Error");
            Equal(Visibility.Visible,error.Visibility);
            Equal(false,error.Text.Contains(Fake));
            Field<TextBox>(w,"Model").Text="typed-id";
            Click(w,"Save");
            Equal("typed-id",saved.Model);
            Equal(ApiFormat.ChatCompletions,saved.Format);
        }

        static void TestPickerCannotApplyWhileFiltering()
        {
            var stub = new CatalogStub { Reply=()=>JsonResult(ModelData) };
            bool saved=false;
            var w = new SettingsWindow(Config(),s=>saved=true,new SettingsClient(stub)).View;
            Click(w,"FetchModels");
            PumpUntil(()=>Field<Grid>(w,"Picker").Visibility == Visibility.Visible);
            Field<TextBox>(w,"Filter").Text="missing";
            Equal(false,Field<Button>(w,"Save").IsDefault);
            Click(w,"Save");
            Equal(false,saved);
            Click(w,"Back");
            Click(w,"Save");
            Equal(true,saved);
        }

        static void TestCancelLookupKeepsDraftAndLetsUserTryAgain()
        {
            var slow=new PendingRead();
            var stub=new CatalogStub { Reply=()=>new HttpResponseMessage(HttpStatusCode.OK) {Content=new StreamContent(slow)} };
            var w=new SettingsWindow(Config(),s=>{},new SettingsClient(stub)).View;
            try
            {
                Field<TextBox>(w,"Model").Text="still-typing";
                Click(w,"FetchModels");
                PumpUntil(()=>slow.Started.IsSet);
                Equal(true,Field<Button>(w,"FetchModels").IsEnabled);
                Equal(true,Field<TextBlock>(w,"FetchLabel").Text.Contains("取消"));
                Click(w,"FetchModels");
                PumpUntil(()=>slow.Released);
                Equal(1,stub.Calls);
                Equal("still-typing",Field<TextBox>(w,"Model").Text);
                Equal(Visibility.Collapsed,Field<Grid>(w,"Picker").Visibility);
                stub.Reply=()=>JsonResult(ModelData);
                Click(w,"FetchModels");
                PumpUntil(()=>Field<Grid>(w,"Picker").Visibility==Visibility.Visible);
                Equal(2,stub.Calls);
                Click(w,"Back");
                Equal("still-typing",Field<TextBox>(w,"Model").Text);
            }
            finally { w.Close(); }
        }

        static void TestChangingCredentialsOrClosingCancelsModelLookup()
        {
            foreach (var change in new[] { "address", "key", "close" })
            {
                var pending = new PendingRead();
                var stub = new CatalogStub { Reply = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(pending) } };
                var w = new SettingsWindow(Config(),s=>{},new SettingsClient(stub)).View;
                Click(w,"FetchModels");
                PumpUntil(()=>pending.Started.IsSet);
                Equal(false,Field<Button>(w,"CheckUpdate").IsEnabled);
                if (change == "address") Field<TextBox>(w,"Address").Text="https://new.invalid/v1";
                else if (change == "key") Field<PasswordBox>(w,"Password").Password="replacement";
                else w.Close();
                PumpUntil(()=>pending.Released);
                Equal(Visibility.Collapsed,Field<Grid>(w,"Picker").Visibility);
                if (change != "close")
                {
                    Equal(true,Field<Button>(w,"CheckUpdate").IsEnabled);
                    w.Close();
                }
            }
        }

        static void TestUpdateNotesOnlyOnceForExistingProfiles()
        {
            string dir = Path.Combine(Path.GetTempPath(),"HuaZhi-"+Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir,"settings.dat");
            string seen = Path.Combine(dir,"last-version.txt");
            try
            {
                Equal(false,ReleaseInfo.RecordVersion(path));
                Equal(false,File.Exists(seen));
                Config().Save(path);
                var before = File.ReadAllBytes(path);
                Equal(true,ReleaseInfo.RecordVersion(path));
                Equal(ReleaseInfo.Current.ToString(),File.ReadAllText(seen));
                Equal(false,ReleaseInfo.RecordVersion(path));
                File.WriteAllText(seen,"1.4.0");
                Equal(true,ReleaseInfo.RecordVersion(path));
                Equal("1.5.0",File.ReadAllText(seen));
                Equal(false,ReleaseInfo.RecordVersion(path));
                File.WriteAllText(seen,"1.1.0");
                Equal(true,ReleaseInfo.RecordVersion(path));
                Equal(false,ReleaseInfo.RecordVersion(path));
                File.WriteAllText(seen,"1.10.0");
                Equal(false,ReleaseInfo.RecordVersion(path));
                Equal("1.10.0",File.ReadAllText(seen));
                Equal(true,System.Linq.Enumerable.SequenceEqual(before,File.ReadAllBytes(path)));
                File.Delete(seen);
                Directory.CreateDirectory(seen);
                Equal(false,ReleaseInfo.RecordVersion(path));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }

        static void TestNarrowSettingsTitleFitsVersionAndUpdateAction()
        {
            var w = new SettingsWindow(new Settings(),s=>{}).View;
            var root = Layout(w,320,340);
            var version = Field<Button>(w,"Version");
            var check = Field<Button>(w,"CheckUpdate");
            Equal(true,version.TranslatePoint(new Point(version.ActualWidth,0),root).X <= check.TranslatePoint(new Point(),root).X);
            var format = Field<ComboBox>(w,"Format");
            Equal(true,format.ActualWidth>=140);
            w.Close();
        }

        static void TestSelectionShortcutRespectsDraftAndModelPicker()
        {
            var fresh=new SettingsWindow(new Settings(),s=>{});
            Equal(false,fresh.CloseForSelection());
            fresh.View.Close();
            var stub=new CatalogStub { Reply=()=>JsonResult(ModelData) };
            var panel=new SettingsWindow(Config(),s=>{throw new Exception();},new SettingsClient(stub));
            var w=panel.View;
            bool closed=false;
            w.Closed+=delegate { closed=true; };
            Field<TextBox>(w,"Model").Text="user-draft";
            Equal(false,panel.CloseForSelection());
            Equal("user-draft",Field<TextBox>(w,"Model").Text);
            Equal(Visibility.Visible,Field<TextBlock>(w,"Error").Visibility);
            Field<TextBox>(w,"Model").Clear();
            Equal(false,panel.CloseForSelection());
            Field<TextBox>(w,"Model").Text="demo-vision";
            Click(w,"FetchModels");
            PumpUntil(()=>Field<Grid>(w,"Picker").Visibility==Visibility.Visible);
            Equal(false,panel.CloseForSelection());
            Equal(false,closed);
            Click(w,"Back");
            Equal(true,panel.CloseForSelection());
            Equal(true,closed);
        }

        static void TestCheckFailureOffersRetryAndUserLookupHasPriority()
        {
            var stub=new CatalogStub { Reply=()=>JsonResult(ModelData) };
            var panel=new SettingsWindow(Config(),s=>{},new SettingsClient(stub));
            int retries=0,requested=0;
            panel.RetryUpdate+=()=>retries++;
            panel.RequestingModels+=()=>requested++;
            panel.ShowUpdate(null,"网络不可用");
            Click(panel.View,"CheckUpdate");
            Equal(1,retries);
            panel.ShowUpdate(new UpdatePackage(ReleaseInfo.Current),"");
            Click(panel.View,"CheckUpdate");
            Equal(1,retries);
            Click(panel.View,"FetchModels");
            Equal(1,requested);
            PumpUntil(()=>Field<Grid>(panel.View,"Picker").Visibility==Visibility.Visible);
            panel.View.Close();
        }

        static void TestReleaseNotesFitAndClose()
        {
            var w = new WhatsNewWindow().View;
            bool closed = false;
            w.Closed += delegate { closed = true; };
            var root = Layout(w,320,340);
            Equal(true,Field<TextBlock>(w,"ReleaseTitle").Text.Contains(ReleaseInfo.Current.ToString()));
            var title=Field<TextBlock>(w,"ReleaseTitle");
            var art=Field<Viewbox>(w,"ReleaseArt");
            Equal(true,art!=null && title.TranslatePoint(new Point(title.ActualWidth,0),root).X+6 <= art.TranslatePoint(new Point(),root).X);
            Equal(true,Field<Button>(w,"GotIt").TranslatePoint(new Point(),root).Y < 310);
            Click(w,"GotIt");
            Equal(true,closed);
        }

        static void TestUpdateCheckAlwaysLeavesChoiceToUser()
        {
            var stub = new CatalogStub { Reply = () => JsonResult("invalid package") };
            var panel = new SettingsWindow(Config(),s=>{},new SettingsClient(stub));
            var w = panel.View;
            var release = Field<Button>(w,"Release");
            var message = Field<TextBlock>(w,"UpdateStatus");
            Equal("v"+ReleaseInfo.Current,Field<Button>(w,"Version").Content);
            Equal(0,stub.Calls);
            panel.ShowUpdate(PackageForTests(),"");
            Equal(true,message.Text.Contains("1.10.0"));
            Equal("立即更新",release.Content);
            Equal(Visibility.Visible,release.Visibility);
            Click(w,"DismissUpdate");
            Equal(0,stub.Calls);
            Equal(Visibility.Collapsed,Field<Border>(w,"UpdateNotice").Visibility);
            Click(w,"CheckUpdate");
            Equal(0,stub.Calls);
            Click(w,"Release");
            PumpUntil(()=>Field<Button>(w,"CheckUpdate").IsEnabled);
            Equal(1,stub.Calls);
            Equal(false,stub.HasBody || stub.Auth!=null);
            Equal(true,w.IsEnabled);
            Equal(Visibility.Visible,Field<Border>(w,"UpdateNotice").Visibility);
            panel.ShowUpdate(new UpdatePackage(ReleaseInfo.Current),"");
            Equal(Visibility.Collapsed,release.Visibility);
            Equal(true,message.Text.Contains("最新"));
            panel.ShowUpdate(null,"暂时无法检查更新 (403)。");
            Equal(false,message.Text.Contains("最新"));
            Equal(Visibility.Collapsed,release.Visibility);
            Equal(1,stub.Calls);
            w.Close();
        }

        static void TestSavedMaskMatchesLengthAndClipsInsideField()
        {
            string dir = Path.Combine(Path.GetTempPath(),"HuaZhi-"+Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir,"settings.dat");
            try
            {
                foreach (int length in new[] { 5, 20, 50, 240 })
                {
                    string secret = new string('k',length);
                    Settings saved = null;
                    var first = new SettingsWindow(new Settings(),s=>saved=s).View;
                    try
                    {
                        Field<TextBox>(first,"Address").Text = Service;
                        Field<TextBox>(first,"Model").Text = "demo-vision";
                        Field<PasswordBox>(first,"Password").Password = secret;
                        Click(first,"Save");
                    }
                    finally { first.Close(); }
                    Equal(true,saved != null);
                    saved.Save(path);
                    var loaded = Settings.Load(path);
                    var reopened = new SettingsWindow(loaded,s=>saved=s).View;
                    try
                    {
                        var password = Field<PasswordBox>(reopened,"Password");
                        var mask = Field<TextBlock>(reopened,"KeyMask");
                        var root = Layout(reopened,320,370);
                        var maskClip = (FrameworkElement)mask.Parent;
                        var maskHost = (FrameworkElement)maskClip.Parent;
                        Equal("",password.Password);
                        Equal(Visibility.Visible,mask.Visibility);
                        Equal(length,mask.Text.Length);
                        Equal(new string(password.PasswordChar,length),mask.Text);
                        Equal(password.FontFamily.Source,mask.FontFamily.Source);
                        Equal(password.FontSize,mask.FontSize);
                        Equal(true,root.ActualWidth <= 320);
                        Equal(true,maskHost.ActualWidth <= 320);
                        double maskLeft = mask.TranslatePoint(new Point(),root).X;
                        double clipLeft = maskClip.TranslatePoint(new Point(),root).X;
                        double clipRight = maskClip.TranslatePoint(new Point(maskClip.ActualWidth,0),root).X;
                        double passLeft = password.TranslatePoint(new Point(),root).X;
                        double passRight = password.TranslatePoint(new Point(password.ActualWidth,0),root).X;
                        Equal(true,maskLeft >= passLeft && clipLeft >= passLeft && clipRight <= passRight + 0.5);
                        Equal(true,mask.FontSize > 0 && mask.ActualHeight <= password.ActualHeight);
                        if (length == 240)
                        {
                            Equal(true,maskClip.ClipToBounds);
                            Equal(true,maskClip.ActualWidth <= password.ActualWidth - 10);
                            Equal(true,mask.ActualWidth > maskClip.ActualWidth);
                        }
                        if (length == 20)
                        {
                            var sameMaskRef = mask.Text;
                            Field<TextBox>(reopened,"Model").Text = "demo-vision-2";
                            Equal(true,object.ReferenceEquals(sameMaskRef,mask.Text));
                            Field<TextBox>(reopened,"Model").Text = "demo-vision";
                            Field<TextBox>(reopened,"Address").Text = "https://other.invalid/v1";
                            Equal(Visibility.Collapsed,mask.Visibility);
                            Equal("",mask.Text);
                            Field<TextBox>(reopened,"Address").Text = Service;
                            Equal(Visibility.Visible,mask.Visibility);
                            Equal(new string(password.PasswordChar,length),mask.Text);
                            password.Password = "abc";
                            Equal(Visibility.Collapsed,mask.Visibility);
                            Equal("",mask.Text);
                            password.Clear();
                            Equal(Visibility.Collapsed,mask.Visibility);
                            Equal("",mask.Text);
                        }
                        else
                        {
                            saved = null;
                            Click(reopened,"Save");
                            Equal(secret,saved.ResolveKey());
                        }
                    }
                    finally { reopened.Close(); }
                }
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }

        static void TestSavedMaskMatchesEnvKeyAndClearsOnBackspace()
        {
            string dir = Path.Combine(Path.GetTempPath(),"HuaZhi-"+Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir,"settings.dat");
            string variable = "TEST_" + Guid.NewGuid().ToString("N") + "_API_KEY";
            try
            {
                Directory.CreateDirectory(dir);
                string secret = new string('e',37);
                Environment.SetEnvironmentVariable(variable,secret);
                using (var buf = new MemoryStream())
                using (var w = new BinaryWriter(buf,System.Text.Encoding.UTF8))
                {
                    w.Write(3); w.Write(Service); w.Write("demo-vision"); w.Write("Alt + Q");
                    w.Write(false); w.Write(variable); w.Write(""); w.Write(false); w.Write((byte)0); w.Flush();
                    File.WriteAllBytes(path,System.Security.Cryptography.ProtectedData.Protect(buf.ToArray(),null,System.Security.Cryptography.DataProtectionScope.CurrentUser));
                }
                var loaded = Settings.Load(path);
                Settings saved = null;
                var view = new SettingsWindow(loaded,s=>saved=s).View;
                try
                {
                    var password = Field<PasswordBox>(view,"Password");
                    var mask = Field<TextBlock>(view,"KeyMask");
                    Equal("",password.Password);
                    Equal(Visibility.Visible,mask.Visibility);
                    Equal(new string(password.PasswordChar,secret.Length),mask.Text);
                    var handle = new System.Windows.Interop.WindowInteropHelper(view).EnsureHandle();
                    password.RaiseEvent(new System.Windows.Input.KeyEventArgs(
                        System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.Interop.HwndSource.FromHwnd(handle),
                        Environment.TickCount,System.Windows.Input.Key.Back) { RoutedEvent = UIElement.PreviewKeyDownEvent });
                    Equal(Visibility.Collapsed,mask.Visibility);
                    Equal("",mask.Text);
                    Equal(Visibility.Visible,Field<TextBlock>(view,"KeyHint").Visibility);
                    Click(view,"Save");
                    Equal(null,saved);
                }
                finally { view.Close(); }
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable,null);
                if (Directory.Exists(dir)) Directory.Delete(dir,true);
            }
        }

        // Render the synthetic control itself. Count the dark runs through the middle of the dots.
        static int DotRow(Window window, double scale, int expected)
        {
            var root=Layout(window,464,560);
            var box=Field<PasswordBox>(window,"Password");
            var center=box.TranslatePoint(new Point(5,box.ActualHeight/2),root);
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)(464*scale),(int)(560*scale),
                96*scale,96*scale,System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(root);
            var row=new Int32Rect((int)Math.Round(center.X*scale),(int)Math.Round(center.Y*scale),
                (int)((box.ActualWidth-10)*scale),1);
            var pixels=new byte[row.Width*4];
            bitmap.CopyPixels(row,pixels,pixels.Length,0);
            int first=-1, count=0;
            bool ink=false;
            for (int x=0;x<row.Width;x++)
            {
                bool dark=pixels[x*4+1]<160;
                if (dark && !ink) { if (first<0) first=x; count++; }
                ink=dark;
            }
            Equal(expected,count);
            return first;
        }

        static void TestSavedMaskAndNewInputShowSameDotsAtDifferentScales()
        {
            foreach (double scale in new[]{1,1.25,1.5,1.75,2})
            {
                var options=Config().Edit(Service,"demo-vision","Alt + Q",false,new string('k',20));
                var w=new SettingsWindow(options,s=>{}).View;
                try
                {
                    System.Windows.Media.VisualTreeHelper.SetRootDpi(w,new DpiScale(scale,scale));
                    int saved=DotRow(w,scale,20);
                    Field<PasswordBox>(w,"Password").Password=new string('y',20);
                    int typed=DotRow(w,scale,20);
                    Console.WriteLine("Synthetic mask at {0:P0}: 20 dots, horizontal shift {1}px",scale,saved-typed);
                    Equal(true,Math.Abs(saved-typed)<=1);
                }
                finally { w.Close(); }
            }
        }

        static void TestUpdateProtectsUnsavedChangesAndAllowsCancel()
        {
            var pending = new PendingRead();
            var stub = new CatalogStub { Reply = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(pending) } };
            var panel = new SettingsWindow(Config(),s=>{},new SettingsClient(stub));
            var w = panel.View;
            panel.ShowUpdate(PackageForTests(),"");
            var model = Field<TextBox>(w,"Model");
            model.Text="unsaved";
            Click(w,"Release");
            Equal(0,stub.Calls);
            Equal("unsaved",model.Text);
            model.Text="demo-vision";
            Click(w,"Release");
            PumpUntil(()=>pending.Started.IsSet);
            Equal(false,panel.CloseForSelection());
            Equal(false,Field<Button>(w,"Save").IsEnabled);
            Equal(false,Field<Button>(w,"RecordShortcut").IsEnabled);
            Click(w,"DismissUpdate");
            PumpUntil(()=>pending.Released);
            Equal(true,Field<Button>(w,"Save").IsEnabled);
            Equal(true,Field<Button>(w,"RecordShortcut").IsEnabled);
            Equal(1,stub.Calls);
            w.Close();
        }
    }
}
