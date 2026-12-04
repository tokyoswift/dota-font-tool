using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

[assembly: AssemblyTitle("Dota Font Tool")]
[assembly: AssemblyProduct("Dota Font Tool")]
[assembly: AssemblyDescription("Свой шрифт в Dota 2 за пару кликов")]
[assembly: AssemblyCompany(DotaFontTool.Brand.Author)]
[assembly: AssemblyCopyright("© 2026 " + DotaFontTool.Brand.Author)]
[assembly: AssemblyVersion("3.0.0.0")]
[assembly: AssemblyFileVersion("3.0.0.0")]

namespace DotaFontTool
{
    // ====== Автор и ссылки ======
    public static class Brand
    {
        public const string Author = "tokyoswift";
        public const string SupportUrl = "https://www.donationalerts.com/r/tokyoswift";
        public const string YoutubeUrl = "https://www.youtube.com/@tokyoswift24";
        public const string TwitchUrl = "https://www.twitch.tv/tokyoswift24";
        public const string TelegramUrl = "https://t.me/tokyoswift24";
        public const string Version = "3.0";
    }

    public class FontEntry
    {
        public string Id;
        public string Name;
        public string FileName;
        public string Hash;
        public string Added;
        public string LastUsed;
        public int Em = 1000;
        public int Glyphs;
        public int Weight = 400;
        public string Family;
        public string Format;
        public bool HasCyrillic = true;
        public Dictionary<string, int> Raw;
        public Dictionary<string, int> Stats;
        public double Scale = 100;
        public double ShiftPct = 0;
        public double SpacingPct = 0;
        public string Mode = "auto";
        public Dictionary<string, int> Manual;
        public bool SetWeight = false;
    }

    public class AppSettings
    {
        public string DotaFonts = "";
        public string InstalledId = "";
        public string SelectedId = "";
        public string Lang = "";
    }

    public class LibItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Sub { get; set; }
        public FontFamily Family { get; set; }
        public FontWeight Weight { get; set; }
        public FontStyle FStyle { get; set; }
        public FontStretch Stretch { get; set; }
        public Visibility InstalledVis { get; set; }
        public string InstalledText { get; set; }
        public string Sample { get; set; }
        public string DeleteText { get; set; }
    }

    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            app.DispatcherUnhandledException += (s, e) =>
            {
                MessageBox.Show(e.Exception.Message, MainController.L("Dota Font Tool — ошибка", "Dota Font Tool — error"), MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            Window w;
            using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
                w = (Window)XamlReader.Load(st);
            new MainController(w);
            app.Run(w);
        }
    }

    public class MainController
    {
        static readonly string[] MetricKeys = { "winAscent", "winDescent", "typoAscent", "typoDescent",
                                                "typoLineGap", "hheaAscent", "hheaDescent", "hheaLineGap" };
        const string RuntimeVersion = "py3.12.10-fonttools4.58.5-r2";
        static readonly Color Green = Color.FromRgb(0x6F, 0xCF, 0x8E);
        static readonly Color Red = Color.FromRgb(0xE0, 0x5A, 0x48);
        static readonly Color Amber = Color.FromRgb(0xE8, 0xC7, 0x7A);

        readonly Window W;
        readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        readonly string AppDir, LibDir, EnginePath, SettingsPath, PreviewDir;
        AppSettings S;
        readonly List<FontEntry> entries = new List<FontEntry>();
        readonly Dictionary<string, Typeface> faces = new Dictionary<string, Typeface>();
        FontEntry cur;
        string python;
        Task<bool> runtimeTask;
        bool loading, syncing, busy;
        Action<string> overlayOk;

        T F<T>(string name) where T : class { return W.FindName(name) as T; }

        static readonly string[] UiFontFiles = { "InterTight-Regular.ttf", "InterTight-Medium.ttf",
                                                 "InterTight-SemiBold.ttf", "InterTight-Bold.ttf", "InterTight-OFL.txt" };

        void LoadUiFont()
        {
            try
            {
                string dir = Path.Combine(AppDir, "fonts");
                Directory.CreateDirectory(dir);
                var asm = Assembly.GetExecutingAssembly();
                foreach (var name in UiFontFiles)
                {
                    string dst = Path.Combine(dir, name);
                    using (var st = asm.GetManifestResourceStream(name))
                    {
                        if (st == null) continue;
                        if (File.Exists(dst) && new FileInfo(dst).Length == st.Length) continue;
                        using (var fs = File.Create(dst)) st.CopyTo(fs);
                    }
                }
                W.FontFamily = new FontFamily(new Uri(dir + "\\"), "./#Inter Tight");
            }
            catch { W.FontFamily = new FontFamily("Segoe UI"); }
        }

        void OpenLicenses()
        {
            string lic = Path.Combine(AppDir, "runtime", "licenses");
            try
            {
                Directory.CreateDirectory(lic);
                string ofl = Path.Combine(AppDir, "fonts", "InterTight-OFL.txt");
                if (File.Exists(ofl)) File.Copy(ofl, Path.Combine(lic, "InterTight-OFL.txt"), true);
            }
            catch { }
            OpenFolder(lic);
        }

        public MainController(Window w)
        {
            W = w;
            AppDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DotaFontTool");
            LibDir = Path.Combine(AppDir, "library");
            Directory.CreateDirectory(LibDir);
            SettingsPath = Path.Combine(AppDir, "settings.v3.json");
            EnginePath = Path.Combine(AppDir, "dota_fonts.py");
            PreviewDir = Path.Combine(Path.GetTempPath(), "DotaFontTool_preview", Process.GetCurrentProcess().Id.ToString());
            Directory.CreateDirectory(PreviewDir);
            using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("dota_fonts.py"))
            using (var fs = File.Create(EnginePath)) st.CopyTo(fs);
            LoadUiFont();

            S = ReadJson<AppSettings>(SettingsPath) ?? new AppSettings();
            if (string.IsNullOrEmpty(S.Lang))
            {
                string sys = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                S.Lang = (sys == "ru" || sys == "uk" || sys == "be" || sys == "kk") ? "ru" : "en";
            }
            En = S.Lang == "en";
            LoadLibrary();

            try
            {
                var ico = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
                W.Icon = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            }
            catch { }

            W.SourceInitialized += (s, e) => EnableDarkTitleBar();
            W.Closing += (s, e) => { SaveCurrent(); SaveSettings(); try { Directory.Delete(PreviewDir, true); } catch { } };
            W.Loaded += (s, e) => OnLoaded();
            W.Activated += (s, e) => { if (!busy) CheckCoreConflict(); };
            W.DragOver += (s, e) => { e.Effects = DragDropEffects.Copy; e.Handled = true; };
            W.Drop += OnDrop;
            W.PreviewKeyDown += OnKey;

            F<Button>("BtnAddFont").Click += (s, e) => PickFonts();
            F<Button>("BtnAddFont2").Click += (s, e) => PickFonts();
            F<Button>("BtnRestore").Click += (s, e) => AskRestore();
            F<Button>("BtnRename").Click += (s, e) => AskRename();
            F<Button>("BtnReset").Click += (s, e) => { SetSlider("Scale", 100); SetSlider("Shift", 0); SetSlider("Spacing", 0); OnControlsChanged(); };
            F<Button>("BtnMetricsAuto").Click += (s, e) => { if (cur != null) { FillManual(ComputeAuto(cur)); OnControlsChanged(); } };
            F<Button>("BtnMetricsRef").Click += (s, e) => PickReferenceMetrics();
            F<Button>("BtnBuild").Click += (s, e) => Build();
            F<Button>("BtnChangePath").Click += (s, e) => ChangePath();
            F<Button>("BtnWarnFix").Click += (s, e) => FixCoreConflict();
            F<Button>("BtnShowLog").Click += (s, e) => ToggleLog();
            F<Button>("BtnOpenOut").Click += (s, e) => OpenFolder(S.DotaFonts);
            F<Button>("BtnSupport").Click += (s, e) => OpenUrl(Brand.SupportUrl);
            F<Button>("BtnAboutSupport").Click += (s, e) => OpenUrl(Brand.SupportUrl);
            F<Button>("BtnAboutYoutube").Click += (s, e) => OpenUrl(Brand.YoutubeUrl);
            F<Button>("BtnAboutTwitch").Click += (s, e) => OpenUrl(Brand.TwitchUrl);
            F<Button>("BtnAboutTelegram").Click += (s, e) => OpenUrl(Brand.TelegramUrl);
            F<Button>("BtnAuthor").Click += (s, e) => ShowAbout(true);
            F<Button>("BtnAbout").Click += (s, e) => ShowAbout(true);
            F<Button>("BtnAboutClose").Click += (s, e) => ShowAbout(false);
            F<Button>("BtnLicenses").Click += (s, e) => OpenLicenses();
            F<Button>("OvOk").Click += (s, e) => CloseOverlay(true);
            F<Button>("OvCancel").Click += (s, e) => CloseOverlay(false);

            var list = F<ListBox>("LibList");
            list.SelectionChanged += (s, e) =>
            {
                var it = list.SelectedItem as LibItem;
                if (it != null && (cur == null || cur.Id != it.Id)) SelectEntry(entries.FirstOrDefault(x => x.Id == it.Id));
            };
            list.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = e.OriginalSource as Button;
                if (b != null && b.Tag is string) { AskDelete((string)b.Tag); e.Handled = true; }
            }));

            foreach (var n in new[] { "ModeAuto", "ModeFont", "ModeManual" })
                F<RadioButton>(n).Checked += (s, e) => OnControlsChanged();
            foreach (var k in MetricKeys)
                F<TextBox>("M_" + k).TextChanged += (s, e) => OnControlsChanged();
            F<CheckBox>("SetWeight").Click += (s, e) => OnControlsChanged();
            WireSlider("Scale");
            WireSlider("Shift");
            WireSlider("Spacing");
            F<Canvas>("PreviewCanvas").SizeChanged += (s, e) => DrawPreview();

            // автор / ссылки
            bool hasSupport = Brand.SupportUrl.Length > 0;
            F<Button>("BtnSupport").Visibility = hasSupport ? Visibility.Visible : Visibility.Collapsed;
            F<Button>("BtnAboutSupport").Visibility = hasSupport ? Visibility.Visible : Visibility.Collapsed;
            F<Button>("BtnAboutYoutube").Visibility = Brand.YoutubeUrl.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            F<Button>("BtnAuthor").Content = "by " + Brand.Author;
            F<Button>("BtnLangRu").Click += (s, e) => SetLanguage(false);
            F<Button>("BtnLangEn").Click += (s, e) => SetLanguage(true);
            CaptureXamlTexts();
            ApplyLanguage();
        }

        // ================= язык =================
        public static bool En;
        public static string L(string ru, string en) { return En ? en : ru; }

        static readonly Dictionary<string, string> XamlEn = new Dictionary<string, string>
        {
            { "Об авторе", "About the author" },
            { "Откроется страница доната: donationalerts.com/r/tokyoswift", "Opens the donation page: donationalerts.com/r/tokyoswift" },
            { "Донат автору на DonationAlerts", "Donate to the author on DonationAlerts" },
            { "Донат автору", "Donate" },
            { "О программе", "About" },
            { "Язык интерфейса", "Interface language" },
            { "Мои шрифты", "My fonts" },
            { "Добавить", "Add" },
            { "Библиотека шрифтов", "Font library" },
            { "Пока пусто", "Nothing here yet" },
            { "Шрифты, которые ты добавишь, останутся здесь вместе с настройками — их можно будет поставить снова в один клик.",
              "Fonts you add stay here with their settings, so you can reinstall them in one click." },
            { "Вернуть стандартный шрифт Доты", "Restore the default Dota font" },
            { "Перетащи сюда файл шрифта", "Drop a font file here" },
            { "Подойдёт любой .ttf или .otf. Программа переименует его для Доты, выровняет по высоте строки и положит в папку игры.",
              "Any .ttf or .otf works. The app renames it for Dota, fits it to the line height and puts it in the game folder." },
            { "Выбрать шрифт…", "Choose a font…" },
            { "Переименовать", "Rename" },
            { "Рамка — высота строки в игре. Текст должен стоять в ней ровно и не вылезать за края.",
              "The frame is the in-game line height. Text should sit evenly inside it without spilling over the edges." },
            { "Размер и положение", "Size and position" },
            { "Сбросить", "Reset" },
            { "Размер букв", "Letter size" },
            { "Размер букв, процентов", "Letter size, percent" },
            { "Выше / ниже", "Up / down" },
            { "Сдвиг по вертикали", "Vertical shift" },
            { "Сдвиг по вертикали, процентов", "Vertical shift, percent" },
            { "Между буквами", "Letter spacing" },
            { "Расстояние между буквами", "Letter spacing" },
            { "Расстояние между буквами, процентов", "Letter spacing, percent" },
            { "Проценты — от размера шрифта.", "Percentages are of the font size." },
            { "Высота строки", "Line height" },
            { "Авто", "Auto" },
            { "Как в шрифте", "As in font" },
            { "Вручную", "Manual" },
            { "Подставить авто", "Fill in auto values" },
            { "Взять из другого шрифта…", "Take from another font…" },
            { "Записать вес 300 / 400 (обычно не нужно)", "Write weight 300 / 400 (usually not needed)" },
            { "Убрать их", "Remove them" },
            { "Папка игры", "Game folder" },
            { "Изменить", "Change" },
            { "Открыть", "Open" },
            { "Установить", "Install" },
            { "Отмена", "Cancel" },
            { "ОК", "OK" },
            { "Программа бесплатная. Если она пригодилась — можно закинуть донат автору через DonationAlerts.",
              "The app is free. If it helped you, you can tip the author via DonationAlerts." },
            { "Донат · DonationAlerts", "Donate · DonationAlerts" },
            { "Программа не связана с Valve Corporation. Dota 2 — товарный знак Valve. Шрифты, которые ты добавляешь, принадлежат их авторам — проверяй лицензию шрифта, если делишься им.",
              "Not affiliated with Valve Corporation. Dota 2 is a trademark of Valve. Fonts you add belong to their authors — check a font's license before sharing it." },
            { "Внутри: Python (PSF), fontTools (MIT), шрифт интерфейса Inter Tight (SIL OFL 1.1).",
              "Includes: Python (PSF), fontTools (MIT), UI font Inter Tight (SIL OFL 1.1)." },
            { "Лицензии", "Licenses" },
            { "Закрыть", "Close" },
        };

        // элементы, текст которых задаёт код — их не трогаем
        static readonly HashSet<string> DynamicNames = new HashSet<string>
        {
            "FfStatus", "ModeHint", "StatusText", "SelName", "SelInfo", "WarnText", "DotaPathText", "BtnShowLog",
            "AboutAuthor", "AboutVersion", "OvTitle", "OvText", "OvOk", "BtnAuthor", "Log", "OvInput",
            "BtnLangRu", "BtnLangEn"
        };

        readonly List<Action> xamlTexts = new List<Action>();

        static string Tr(string ru) { string en; return En && ru != null && XamlEn.TryGetValue(ru, out en) ? en : ru; }

        void CaptureXamlTexts() { CaptureNode(W); }

        void CaptureNode(object node)
        {
            var fe = node as FrameworkElement;
            if (fe != null && !DynamicNames.Contains(fe.Name ?? ""))
            {
                var tb = fe as TextBlock;
                if (tb != null && XamlEn.ContainsKey(tb.Text ?? "")) { string ru = tb.Text; xamlTexts.Add(() => tb.Text = Tr(ru)); }
                var cc = fe as ContentControl;
                if (cc != null && cc.Content is string && XamlEn.ContainsKey((string)cc.Content)) { string ru = (string)cc.Content; xamlTexts.Add(() => cc.Content = Tr(ru)); }
                if (fe.ToolTip is string && XamlEn.ContainsKey((string)fe.ToolTip)) { string ru = (string)fe.ToolTip; xamlTexts.Add(() => fe.ToolTip = Tr(ru)); }
                string an = AutomationProperties.GetName(fe);
                if (!string.IsNullOrEmpty(an) && XamlEn.ContainsKey(an)) { string ru = an; xamlTexts.Add(() => AutomationProperties.SetName(fe, Tr(ru))); }
            }
            var d = node as DependencyObject;
            if (d == null) return;
            foreach (var child in LogicalTreeHelper.GetChildren(d)) CaptureNode(child);
        }

        void SetLanguage(bool en)
        {
            if (En == en) return;
            En = en;
            S.Lang = en ? "en" : "ru";
            SaveSettings();
            ApplyLanguage();
        }

        void ApplyLanguage()
        {
            foreach (var a in xamlTexts) a();
            W.Language = System.Windows.Markup.XmlLanguage.GetLanguage(En ? "en-US" : "ru-RU");
            var on = new SolidColorBrush(Color.FromRgb(0xED, 0xED, 0xED));
            var off = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A));
            F<Button>("BtnLangRu").Foreground = En ? off : on;
            F<Button>("BtnLangEn").Foreground = En ? on : off;
            F<Button>("BtnLangRu").FontWeight = En ? FontWeights.Normal : FontWeights.SemiBold;
            F<Button>("BtnLangEn").FontWeight = En ? FontWeights.SemiBold : FontWeights.Normal;
            F<TextBlock>("AboutAuthor").Text = L("Автор: ", "Author: ") + Brand.Author + "  ·  Telegram: @tokyoswift24";
            F<TextBlock>("AboutVersion").Text = L("Версия ", "Version ") + Brand.Version;
            F<TextBlock>("FfStatus").Text = L(engRu, engEn);
            F<Button>("BtnShowLog").Content = F<Border>("LogPanel").Visibility == Visibility.Visible ? L("Скрыть журнал", "Hide log") : L("Журнал", "Log");
            if (!W.IsLoaded) return;
            RefreshPath();
            CheckCoreConflict();
            RefreshLibrary(cur == null ? S.SelectedId : cur.Id);
            UpdateSelInfo();
            UpdateModeUi();
            DrawPreview();
            SetStatus("", false);
        }

        // ================= запуск =================
        async void OnLoaded()
        {
            if (string.IsNullOrEmpty(S.DotaFonts) || !Directory.Exists(Path.GetDirectoryName(S.DotaFonts)))
            {
                var g = FindDotaGame();
                if (g != null) S.DotaFonts = Path.Combine(g, @"dota\panorama\fonts");
            }
            RefreshPath();
            RefreshLibrary(S.SelectedId);
            CheckCoreConflict();
            SetStatus("", false);
            await EnsureRuntime();
            await MigrateOldSource();
        }

        async Task MigrateOldSource()
        {
            // перенос шрифта из прошлой версии программы
            string old = Path.Combine(AppDir, "settings.json");
            if (!File.Exists(old) || entries.Count > 0) return;
            try
            {
                var d = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(old, Encoding.UTF8));
                object src;
                if (d != null && d.TryGetValue("Source", out src) && src is string && File.Exists((string)src))
                    await AddFont((string)src);
                File.Move(old, old + ".bak");
            }
            catch { }
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (F<Grid>("Overlay").Visibility == Visibility.Visible) { CloseOverlay(false); e.Handled = true; }
                else if (F<Grid>("AboutOverlay").Visibility == Visibility.Visible) { ShowAbout(false); e.Handled = true; }
                else if (F<Border>("LogPanel").Visibility == Visibility.Visible) { ToggleLog(); e.Handled = true; }
            }
            else if (e.Key == Key.Delete && F<ListBox>("LibList").IsKeyboardFocusWithin && cur != null)
            {
                AskDelete(cur.Id); e.Handled = true;
            }
        }

        // ================= json / настройки =================
        T ReadJson<T>(string path) where T : class
        {
            try { if (File.Exists(path)) return Json.Deserialize<T>(File.ReadAllText(path, Encoding.UTF8)); }
            catch { }
            return null;
        }

        void WriteJson(string path, object o)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(o), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        void SaveSettings()
        {
            try { WriteJson(SettingsPath, S); } catch { }
        }

        // ================= библиотека =================
        string EntryDir(FontEntry e) { return Path.Combine(LibDir, e.Id); }
        string EntryFont(FontEntry e) { return Path.Combine(EntryDir(e), e.FileName); }

        void LoadLibrary()
        {
            entries.Clear();
            foreach (var d in Directory.GetDirectories(LibDir))
            {
                var e = ReadJson<FontEntry>(Path.Combine(d, "entry.json"));
                if (e != null && e.Id == Path.GetFileName(d) && File.Exists(EntryFont(e))) entries.Add(e);
            }
        }

        void SaveEntry(FontEntry e)
        {
            try { WriteJson(Path.Combine(EntryDir(e), "entry.json"), e); } catch { }
        }

        void SaveCurrent() { if (cur != null) SaveEntry(cur); }

        void RefreshLibrary(string selectId)
        {
            var list = F<ListBox>("LibList");
            var items = new List<LibItem>();
            foreach (var e in entries.OrderByDescending(x => x.Id == S.InstalledId)
                                     .ThenByDescending(x => x.LastUsed ?? "")
                                     .ThenByDescending(x => x.Added ?? ""))
            {
                var tf = GetTypeface(e);
                items.Add(new LibItem
                {
                    Id = e.Id,
                    Name = e.Name,
                    Sub = Describe(e),
                    Family = tf.FontFamily,
                    Weight = tf.Weight,
                    FStyle = tf.Style,
                    Stretch = tf.Stretch,
                    InstalledVis = e.Id == S.InstalledId ? Visibility.Visible : Visibility.Collapsed,
                    InstalledText = L("  ·  установлен", "  ·  installed"),
                    Sample = L("Аа Победа 42:17", "Aa Victory 42:17"),
                    DeleteText = L("Удалить из библиотеки", "Remove from library")
                });
            }
            loading = true;
            list.ItemsSource = items;
            loading = false;
            bool empty = items.Count == 0;
            F<StackPanel>("LibEmpty").Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            var sel = items.FirstOrDefault(i => i.Id == selectId) ?? items.FirstOrDefault();
            if (sel != null)
            {
                list.SelectedItem = sel;
                if (cur == null || cur.Id != sel.Id) SelectEntry(entries.First(x => x.Id == sel.Id));
            }
            else
            {
                cur = null;
                F<Border>("MainEmpty").Visibility = Visibility.Visible;
                F<Grid>("MainContent").Visibility = Visibility.Collapsed;
            }
        }

        static string Describe(FontEntry e)
        {
            var parts = new List<string>();
            if (Math.Abs(e.Scale - 100) > 0.01) parts.Add(L("размер ", "size ") + Num(e.Scale) + "%");
            if (Math.Abs(e.ShiftPct) > 0.01) parts.Add(L("сдвиг ", "shift ") + Num(e.ShiftPct) + "%");
            if (Math.Abs(e.SpacingPct) > 0.01) parts.Add(L("интервал ", "spacing ") + Num(e.SpacingPct) + "%");
            if (e.Mode == "manual") parts.Add(L("свои метрики", "custom metrics"));
            if (!e.HasCyrillic) parts.Add(L("нет кириллицы", "no Cyrillic"));
            return parts.Count == 0 ? L("без изменений", "no changes") : string.Join(" · ", parts);
        }

        static string Num(double v) { return Math.Round(v, 1).ToString(CultureInfo.InvariantCulture); }

        Typeface GetTypeface(FontEntry e)
        {
            Typeface tf;
            if (faces.TryGetValue(e.Id, out tf)) return tf;
            // вторая попытка — с новым именем файла, на случай если WPF закешировал неудачную загрузку
            tf = LoadFace(e, e.Id) ?? LoadFace(e, e.Id + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            if (tf == null)
            {
                Log(L("Предпросмотр: не получилось загрузить «" + e.Name + "», показываю системный шрифт. Установка при этом работает.",
                    "Preview: couldn't load “" + e.Name + "”, showing a system font instead. Installing still works."));
                tf = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            }
            faces[e.Id] = tf;
            return tf;
        }

        Typeface LoadFace(FontEntry e, string name)
        {
            try
            {
                // WPF запоминает содержимое папки при первой загрузке шрифта из неё,
                // поэтому каждой копии — своя отдельная папка, иначе новые файлы «не видны».
                string dir = Path.Combine(PreviewDir, name);
                Directory.CreateDirectory(dir);
                string copy = Path.Combine(dir, "font" + Path.GetExtension(e.FileName).ToLowerInvariant());
                if (!File.Exists(copy) || new FileInfo(copy).Length != new FileInfo(EntryFont(e)).Length)
                    File.Copy(EntryFont(e), copy, true);
                var gt = new GlyphTypeface(new Uri(copy));
                string fam = gt.Win32FamilyNames.Values.FirstOrDefault() ?? gt.FamilyNames.Values.First();
                var family = new FontFamily(new Uri(dir + "\\"), "./" + Path.GetFileName(copy) + "#" + fam);
                var t = family.GetTypefaces().FirstOrDefault() ?? new Typeface(family, gt.Style, gt.Weight, gt.Stretch);
                GlyphTypeface check;
                if (!t.TryGetGlyphTypeface(out check))
                {
                    Log(L("Предпросмотр: шрифт «" + e.Name + "» не открылся (" + name + ").", "Preview: font “" + e.Name + "” did not open (" + name + ")."));
                    return null;
                }
                return t;
            }
            catch (Exception ex)
            {
                Log(L("Предпросмотр: ошибка загрузки «" + e.Name + "»: ", "Preview: error loading “" + e.Name + "”: ") + ex.Message);
                Log("  " + ex.GetType().Name + ": " + string.Join(" | ", (ex.StackTrace ?? "").Split('\n').Take(6).Select(l => l.Trim())));
                return null;
            }
        }

        void PickFonts()
        {
            var d = new OpenFileDialog();
            d.Filter = L("Шрифты (*.ttf;*.otf)|*.ttf;*.otf", "Fonts (*.ttf;*.otf)|*.ttf;*.otf");
            d.Title = L("Выбери шрифт", "Choose a font");
            d.Multiselect = true;
            if (d.ShowDialog(W) == true) AddFonts(d.FileNames);
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            var fonts = files.Where(f => Regex.IsMatch(f, @"\.(ttf|otf)$", RegexOptions.IgnoreCase)).ToArray();
            if (fonts.Length == 0) { SetStatus(L("Это не шрифт. Нужен файл .ttf или .otf", "That's not a font. You need a .ttf or .otf file."), true); return; }
            AddFonts(fonts);
        }

        async void AddFonts(string[] files)
        {
            foreach (var f in files) await AddFont(f);
        }

        static string Sha1(string path)
        {
            using (var sha = SHA1.Create())
            using (var fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        async Task AddFont(string path)
        {
            string hash;
            try { hash = Sha1(path); }
            catch (Exception ex) { SetStatus(L("Не удалось прочитать файл: ", "Couldn't read the file: ") + ex.Message, true); return; }
            var existing = entries.FirstOrDefault(x => x.Hash == hash);
            if (existing != null)
            {
                RefreshLibrary(existing.Id);
                SetStatus(L("Этот шрифт уже есть в библиотеке — «" + existing.Name + "».", "This font is already in your library: “" + existing.Name + "”."), false);
                return;
            }
            if (!await EnsureRuntime()) return;

            var e = new FontEntry();
            e.Id = DateTime.Now.ToString("yyyyMMddHHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            e.FileName = "font" + Path.GetExtension(path).ToLowerInvariant();
            e.Hash = hash;
            e.Added = DateTime.Now.ToString("s");
            Directory.CreateDirectory(EntryDir(e));
            File.Copy(path, EntryFont(e), true);

            SetStatus(L("Читаю шрифт ", "Reading ") + Path.GetFileName(path) + "…", false);
            var info = await RunInfo(EntryFont(e));
            if (info == null)
            {
                try { Directory.Delete(EntryDir(e), true); } catch { }
                SetStatus(L("Не получилось открыть " + Path.GetFileName(path) + ". Подробности — в журнале.", "Couldn't open " + Path.GetFileName(path) + ". See the log for details."), true);
                return;
            }
            e.Em = Convert.ToInt32(info["em"]);
            e.Glyphs = Convert.ToInt32(info["glyphs"]);
            e.Weight = Convert.ToInt32(info["weight"]);
            e.Family = Convert.ToString(info["family"]);
            e.Format = Convert.ToString(info["format"]);
            e.Raw = ToIntDict(info["metrics"], MetricKeys);
            var st = info["stats"] as Dictionary<string, object>;
            e.Stats = ToIntDict(st, new[] { "capHeight", "xHeight", "top", "bottom" });
            e.HasCyrillic = st != null && st.ContainsKey("hasCyrillic") && (bool)st["hasCyrillic"];
            e.Name = NiceName(Convert.ToString(info["fullname"]), e.Family, path);
            SaveEntry(e);
            entries.Add(e);
            SaveCurrent();
            RefreshLibrary(e.Id);
            SetStatus(e.HasCyrillic ? L("Шрифт «" + e.Name + "» добавлен.", "Font “" + e.Name + "” added.") :
                      L("Шрифт «" + e.Name + "» добавлен, но в нём нет русских букв — в игре они будут стандартными.",
                        "Font “" + e.Name + "” added, but it has no Cyrillic letters — Russian text in game will use the default font."), !e.HasCyrillic);
        }

        static string NiceName(string full, string family, string path)
        {
            string n = string.IsNullOrWhiteSpace(full) ? family : full;
            if (string.IsNullOrWhiteSpace(n) || Regex.IsMatch(n, "^(Radiance|Reaver)", RegexOptions.IgnoreCase))
                n = Path.GetFileNameWithoutExtension(path);
            return n.Replace('-', ' ').Trim();
        }

        static Dictionary<string, int> ToIntDict(object o, string[] keys)
        {
            var d = o as Dictionary<string, object>;
            var r = new Dictionary<string, int>();
            if (d == null) return r;
            foreach (var k in keys) if (d.ContainsKey(k)) r[k] = Convert.ToInt32(d[k]);
            return r;
        }

        void AskDelete(string id)
        {
            var e = entries.FirstOrDefault(x => x.Id == id);
            if (e == null) return;
            string extra = e.Id == S.InstalledId ? L(" Он сейчас стоит в игре — там он останется, пока не поставишь другой или не вернёшь стандартный.", " It is installed right now — it stays in the game until you install another font or restore the default.") : "";
            ShowDialog(L("Удалить «" + e.Name + "» из библиотеки?", "Remove “" + e.Name + "” from the library?"),
                L("Файл шрифта и его настройки будут удалены из программы.", "The font file and its settings will be removed from the app.") + extra,
                L("Удалить", "Remove"), null, _ =>
                {
                    entries.Remove(e);
                    faces.Remove(e.Id);
                    try { Directory.Delete(EntryDir(e), true); } catch { }
                    if (cur == e) cur = null;
                    RefreshLibrary(null);
                    SetStatus(L("«" + e.Name + "» удалён из библиотеки.", "“" + e.Name + "” removed from the library."), false);
                });
        }

        void AskRename()
        {
            if (cur == null) return;
            var e = cur;
            ShowDialog(L("Название в библиотеке", "Name in library"), L("Как подписать этот шрифт у тебя в списке.", "How this font is labeled in your list."), L("Сохранить", "Save"), e.Name, v =>
            {
                v = (v ?? "").Trim();
                if (v.Length == 0) return;
                e.Name = v;
                SaveEntry(e);
                F<TextBlock>("SelName").Text = v;
                RefreshLibrary(e.Id);
            });
        }

        // ================= выбранный шрифт =================
        void SelectEntry(FontEntry e)
        {
            if (e == null) return;
            SaveCurrent();
            cur = e;
            S.SelectedId = e.Id;
            loading = true;
            SetSlider("Scale", e.Scale);
            SetSlider("Shift", e.ShiftPct);
            SetSlider("Spacing", e.SpacingPct);
            F<RadioButton>(e.Mode == "manual" ? "ModeManual" : e.Mode == "font" ? "ModeFont" : "ModeAuto").IsChecked = true;
            FillManual(e.Manual ?? ComputeAuto(e));
            F<CheckBox>("SetWeight").IsChecked = e.SetWeight;
            loading = false;

            F<Border>("MainEmpty").Visibility = Visibility.Collapsed;
            F<Grid>("MainContent").Visibility = Visibility.Visible;
            F<TextBlock>("SelName").Text = e.Name;
            UpdateSelInfo();
            UpdateModeUi();
            DrawPreview();
        }

        void UpdateSelInfo()
        {
            var e = cur;
            if (e == null) return;
            bool renamed = Regex.IsMatch(e.Family ?? "", "^(Radiance|Reaver)", RegexOptions.IgnoreCase);
            F<TextBlock>("SelInfo").Text = string.Format(L("{0}{1} · {2} символов{3}", "{0}{1} · {2} glyphs{3}"),
                renamed || string.IsNullOrEmpty(e.Family) ? "" : e.Family + " · ", (e.Format ?? "").ToUpperInvariant(), e.Glyphs,
                e.HasCyrillic ? "" : " · " + L("без кириллицы", "no Cyrillic"));
        }

        void OnControlsChanged()
        {
            if (loading || cur == null) return;
            cur.Scale = BoxValue("Scale", 100);
            cur.ShiftPct = BoxValue("Shift", 0);
            cur.SpacingPct = BoxValue("Spacing", 0);
            cur.Mode = F<RadioButton>("ModeManual").IsChecked == true ? "manual" : F<RadioButton>("ModeFont").IsChecked == true ? "font" : "auto";
            Dictionary<string, int> m;
            if (cur.Mode == "manual" && ReadManual(out m)) cur.Manual = m;
            cur.SetWeight = F<CheckBox>("SetWeight").IsChecked == true;
            UpdateModeUi();
            DrawPreview();
        }

        void UpdateModeUi()
        {
            string mode = cur == null ? "auto" : cur.Mode;
            F<StackPanel>("ManualPanel").Visibility = mode == "manual" ? Visibility.Visible : Visibility.Collapsed;
            F<TextBlock>("ModeHint").Text =
                mode == "auto" ? L("Программа измерит буквы и поставит текст ровно по центру строки, чтобы ничего не обрезалось. Подходит почти всегда.",
                                   "The app measures the letters and centers the text in the line so nothing gets cut off. Works almost always.") :
                mode == "font" ? L("Высота строки останется такой, какую задал автор шрифта. Если в игре текст обрезается или съезжает — выбери «Авто».",
                                   "The line height stays as the font's author set it. If text gets cut off or shifted in game, pick “Auto”.") :
                                 L("Для опытных: значения в единицах шрифта (у этого шрифта " + (cur == null ? 0 : cur.Em) + " ед. = размер шрифта).",
                                   "Advanced: values in font units (for this font " + (cur == null ? 0 : cur.Em) + " units = font size).");
        }

        // ================= слайдеры =================
        void WireSlider(string name)
        {
            var sl = F<Slider>(name + "Slider");
            var tb = F<TextBox>(name + "Box");
            sl.ValueChanged += (s, e) =>
            {
                if (syncing) return;
                syncing = true;
                double step = name == "Scale" ? 1 : 0.5;
                double v = Math.Round(sl.Value / step) * step;
                tb.Text = Num(v);
                syncing = false;
                OnControlsChanged();
            };
            tb.TextChanged += (s, e) =>
            {
                if (syncing) return;
                double v;
                if (double.TryParse(tb.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                {
                    syncing = true;
                    if (v < sl.Minimum) sl.Minimum = v;
                    if (v > sl.Maximum) sl.Maximum = v;
                    sl.Value = v;
                    syncing = false;
                    OnControlsChanged();
                }
            };
        }

        void SetSlider(string name, double v)
        {
            var sl = F<Slider>(name + "Slider");
            if (v < sl.Minimum) sl.Minimum = v;
            if (v > sl.Maximum) sl.Maximum = v;
            syncing = true;
            sl.Value = v;
            F<TextBox>(name + "Box").Text = Num(v);
            syncing = false;
        }

        double BoxValue(string name, double def)
        {
            double v;
            if (double.TryParse(F<TextBox>(name + "Box").Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                return v;
            return def;
        }

        // ================= метрики =================
        static int StatOr(FontEntry e, string k, int def)
        {
            return e.Stats != null && e.Stats.ContainsKey(k) ? e.Stats[k] : def;
        }

        // Авто: высота строки вмещает все буквы (Й, Ё, у, р…), а заглавные стоят ровно по центру.
        static Dictionary<string, int> ComputeAuto(FontEntry e)
        {
            double k = e.Scale / 100.0;
            double cap = StatOr(e, "capHeight", (int)(e.Em * 0.7)) * k;
            double top = StatOr(e, "top", (int)(e.Em * 0.9)) * k;
            double bottom = StatOr(e, "bottom", (int)(-e.Em * 0.2)) * k;
            double center = cap / 2;
            double half = Math.Max(top - center, center - bottom);
            double pad = e.Em * 0.03;
            int asc = (int)Math.Round(center + half + pad);
            int desc = Math.Max(0, (int)Math.Round(half + pad - center));
            return new Dictionary<string, int>
            {
                { "winAscent", asc }, { "winDescent", desc },
                { "typoAscent", asc }, { "typoDescent", -desc }, { "typoLineGap", 0 },
                { "hheaAscent", asc }, { "hheaDescent", -desc }, { "hheaLineGap", 0 }
            };
        }

        Dictionary<string, int> EffectiveMetrics(FontEntry e)
        {
            if (e.Mode == "auto") return ComputeAuto(e);
            if (e.Mode == "manual" && e.Manual != null) return e.Manual;
            return e.Raw;
        }

        void FillManual(Dictionary<string, int> m)
        {
            bool was = loading;
            loading = true;
            foreach (var k in MetricKeys)
                if (m != null && m.ContainsKey(k)) F<TextBox>("M_" + k).Text = m[k].ToString(CultureInfo.InvariantCulture);
            loading = was;
        }

        bool ReadManual(out Dictionary<string, int> m)
        {
            m = new Dictionary<string, int>();
            foreach (var k in MetricKeys)
            {
                int v;
                if (!int.TryParse(F<TextBox>("M_" + k).Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return false;
                m[k] = v;
            }
            return true;
        }

        async void PickReferenceMetrics()
        {
            if (cur == null || !await EnsureRuntime()) return;
            var d = new OpenFileDialog();
            d.Filter = L("Шрифты (*.ttf;*.otf)|*.ttf;*.otf", "Fonts (*.ttf;*.otf)|*.ttf;*.otf");
            d.Title = L("Шрифт, из которого взять высоту строки", "Font to take the line height from");
            if (d.ShowDialog(W) != true) return;
            var info = await RunInfo(d.FileName);
            if (info == null) { SetStatus(L("Не удалось прочитать этот шрифт.", "Couldn't read this font."), true); return; }
            var m = ToIntDict(info["metrics"], MetricKeys);
            int refEm = Convert.ToInt32(info["em"]);
            if (refEm != cur.Em)
                foreach (var key in MetricKeys) m[key] = (int)Math.Round(m[key] * (double)cur.Em / refEm);
            FillManual(m);
            OnControlsChanged();
            SetStatus(L("Метрики взяты из ", "Metrics taken from ") + Path.GetFileName(d.FileName) +
                (refEm != cur.Em ? L(" и пересчитаны под размер этого шрифта.", " and rescaled to this font's size.") : "."), false);
        }

        // ================= предпросмотр =================
        void DrawPreview()
        {
            var cv = F<Canvas>("PreviewCanvas");
            if (cv == null) return;
            cv.Children.Clear();
            if (cur == null || cv.ActualWidth < 50) return;
            var tf = GetTypeface(cur);
            var m = EffectiveMetrics(cur) ?? cur.Raw;
            double em = cur.Em;
            double asc = m["hheaAscent"], desc = -m["hheaDescent"];
            double scale = cur.Scale / 100.0;
            double shift = cur.ShiftPct / 100.0;
            double spacing = cur.SpacingPct / 100.0;

            double h = cv.ActualHeight, w = cv.ActualWidth;
            DrawSample(cv, tf, L("ПОБЕДА СИЛ СВЕТА", "RADIANT VICTORY"), Math.Min(44, h * 0.2), h * 0.30, w, asc, desc, em, scale, shift, spacing, true);
            DrawSample(cv, tf, L("Йоу, gg wp · Рошан убит 42:17", "gg wp · Roshan has been slain 42:17"), Math.Min(26, h * 0.12), h * 0.74, w, asc, desc, em, scale, shift, spacing, false);
        }

        void DrawSample(Canvas cv, Typeface tf, string text, double size, double centerY, double width,
                        double asc, double desc, double em, double scale, double shift, double spacing, bool bigBand)
        {
            double k = size / em;
            double baseline = centerY + (asc - desc) / 2 * k;
            double top = baseline - asc * k, bandH = (asc + desc) * k;

            var band = new System.Windows.Shapes.Rectangle
            {
                Width = width - 36, Height = Math.Max(1, bandH), RadiusX = 3, RadiusY = 3,
                Fill = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16)),
                Stroke = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A)), StrokeThickness = 1
            };
            Canvas.SetLeft(band, 18); Canvas.SetTop(band, top);
            cv.Children.Add(band);

            var bl = new System.Windows.Shapes.Line
            {
                X1 = 18, X2 = width - 18, Y1 = baseline, Y2 = baseline,
                Stroke = new SolidColorBrush(Color.FromRgb(0x4A, 0x4A, 0x4A)), StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection(new double[] { 3, 3 })
            };
            cv.Children.Add(bl);

            double fs = Math.Max(1, size * scale);
            double y = baseline - shift * size;
            double x = 32;
            var brush = Brushes.White;
            double dpi = VisualTreeHelper.GetDpi(cv).PixelsPerDip;
            if (Math.Abs(spacing) < 1e-6)
            {
                var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, fs, brush, dpi);
                AddText(cv, text, tf, fs, x, y - ft.Baseline);
            }
            else
            {
                foreach (char c in text)
                {
                    var ft = new FormattedText(c.ToString(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, fs, brush, dpi);
                    AddText(cv, c.ToString(), tf, fs, x, y - ft.Baseline);
                    x += ft.WidthIncludingTrailingWhitespace + spacing * size;
                }
            }
        }

        static void AddText(Canvas cv, string s, Typeface tf, double fs, double x, double top)
        {
            var tb = new TextBlock
            {
                Text = s, FontFamily = tf.FontFamily, FontWeight = tf.Weight, FontStyle = tf.Style, FontStretch = tf.Stretch,
                FontSize = fs, Foreground = Brushes.White
            };
            Canvas.SetLeft(tb, x); Canvas.SetTop(tb, top);
            cv.Children.Add(tb);
        }

        // ================= движок =================
        string engRu = "проверка…", engEn = "checking…";

        void SetEngineStatus(string ru, string en, Color dot)
        {
            engRu = ru; engEn = en;
            F<System.Windows.Shapes.Ellipse>("FfDot").Fill = new SolidColorBrush(dot);
            F<TextBlock>("FfStatus").Text = L(ru, en);
        }

        Task<bool> EnsureRuntime()
        {
            if (runtimeTask != null) return runtimeTask;
            string rtDir = Path.Combine(AppDir, "runtime");
            string py = Path.Combine(rtDir, "python.exe");
            string marker = Path.Combine(rtDir, "version.txt");
            if (File.Exists(py) && File.Exists(marker) && File.ReadAllText(marker).Trim() == RuntimeVersion)
            {
                python = py;
                SetEngineStatus("Движок готов", "Engine ready", Green);
                return runtimeTask = Task.FromResult(true);
            }
            SetEngineStatus("Подготовка (один раз)…", "Preparing (one time)…", Amber);
            runtimeTask = Task.Run(() =>
            {
                string tmp = rtDir + "_new";
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("runtime.zip"))
                using (var zip = new System.IO.Compression.ZipArchive(st))
                    System.IO.Compression.ZipFileExtensions.ExtractToDirectory(zip, tmp);
                File.WriteAllText(Path.Combine(tmp, "version.txt"), RuntimeVersion);
                if (Directory.Exists(rtDir)) Directory.Delete(rtDir, true);
                Directory.Move(tmp, rtDir);
                return true;
            }).ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    SetEngineStatus("Ошибка движка", "Engine error", Red);
                    Log(L("Не удалось распаковать движок: ", "Couldn't unpack the engine: ") + t.Exception.GetBaseException().Message);
                    runtimeTask = null;
                    return false;
                }
                python = py;
                SetEngineStatus("Движок готов", "Engine ready", Green);
                return true;
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return runtimeTask;
        }

        Task<int> RunEngine(string args, Action<string> onLine, StringBuilder err)
        {
            string exe = python;
            return Task.Run(() =>
            {
                var psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
                psi.EnvironmentVariables["DFT_LANG"] = En ? "en" : "ru";
                psi.WorkingDirectory = AppDir;
                using (var p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += (s, e) => { if (e.Data != null && onLine != null) onLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    p.WaitForExit();
                    return p.ExitCode;
                }
            });
        }

        static string Q(string s) { return "\"" + s + "\""; }

        string lastError = "";

        Dictionary<string, object> ReadResult(string path, StringBuilder err)
        {
            lastError = "";
            try
            {
                var r = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                File.Delete(path);
                if (r != null && r.ContainsKey("ok") && (bool)r["ok"]) return r;
                lastError = r != null && r.ContainsKey("error") ? Convert.ToString(r["error"]) : "";
                Log(L("Ошибка: ", "Error: ") + (lastError.Length > 0 ? lastError : L("неизвестно", "unknown")));
            }
            catch { Log(L("Движок не вернул результат.", "The engine returned no result.")); }
            foreach (var l in err.ToString().Split('\n').Where(l => l.Trim().Length > 0).Reverse().Take(10).Reverse())
                Log("  " + l.TrimEnd());
            return null;
        }

        async Task<Dictionary<string, object>> RunInfo(string font)
        {
            string res = Path.Combine(AppDir, "info_" + Guid.NewGuid().ToString("N") + ".json");
            var err = new StringBuilder();
            await RunEngine("-X utf8 " + Q(EnginePath) + " info " + Q(font) + " " + Q(res), null, err);
            return ReadResult(res, err);
        }

        // ================= установка =================
        async void Build()
        {
            if (busy) return;
            if (cur == null) { SetStatus(L("Сначала добавь шрифт.", "Add a font first."), true); return; }
            if (string.IsNullOrEmpty(S.DotaFonts) || !Directory.Exists(Path.GetDirectoryName(S.DotaFonts)))
            {
                SetStatus(L("Не найдена папка Dota 2 — нажми «Изменить» и укажи папку «dota 2 beta».", "Dota 2 folder not found — click “Change” and select the “dota 2 beta” folder."), true);
                return;
            }
            if (cur.Mode == "manual")
            {
                Dictionary<string, int> mm;
                if (!ReadManual(out mm)) { SetStatus(L("В ручных метриках во всех 8 полях должны быть целые числа.", "All 8 manual metric fields must be whole numbers."), true); return; }
                cur.Manual = mm;
            }
            if (!await EnsureRuntime()) return;

            var e = cur;
            var cfg = new Dictionary<string, object>();
            cfg["source"] = EntryFont(e);
            cfg["outputs"] = new List<object> { new Dictionary<string, object> { { "folder", S.DotaFonts }, { "format", "ttf" } } };
            cfg["asideDir"] = Path.Combine(AppDir, "backup", DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"), "locked");
            cfg["scale"] = e.Scale;
            cfg["shiftY"] = Math.Round(e.ShiftPct / 100.0 * e.Em);
            cfg["spacing"] = Math.Round(e.SpacingPct / 100.0 * e.Em);
            cfg["setWeight"] = e.Mode == "manual" && e.SetWeight;
            if (e.Mode != "font") cfg["metrics"] = EffectiveMetrics(e);

            SaveEntry(e);
            busy = true;
            F<Button>("BtnBuild").IsEnabled = false;
            F<ProgressBar>("Busy").Visibility = Visibility.Visible;
            F<TextBox>("Log").Clear();
            SetStatus(L("Устанавливаю «" + e.Name + "»…", "Installing “" + e.Name + "”…"), false);
            Log(L("Шрифт: ", "Font: ") + e.Name);
            try
            {
                string cfgPath = Path.Combine(AppDir, "build.json");
                File.WriteAllText(cfgPath, Json.Serialize(cfg), new UTF8Encoding(false));
                string res = Path.Combine(AppDir, "build_result.json");
                if (File.Exists(res)) File.Delete(res);
                var err = new StringBuilder();
                await RunEngine("-X utf8 " + Q(EnginePath) + " build " + Q(cfgPath) + " " + Q(res),
                    line => W.Dispatcher.BeginInvoke(new Action(() => Log(line))), err);
                await Task.Delay(50);
                if (ReadResult(res, err) != null)
                {
                    int moved = CleanFontsFolder();
                    S.InstalledId = e.Id;
                    e.LastUsed = DateTime.Now.ToString("s");
                    SaveEntry(e);
                    SaveSettings();
                    RefreshLibrary(e.Id);
                    CheckCoreConflict();
                    bool running = Process.GetProcessesByName("dota2").Length > 0;
                    string cleaned = moved > 0 ? L("Лишних файлов убрано из папки: " + moved + " (копия сохранена). ", "Extra files moved out of the folder: " + moved + " (backed up). ") : "";
                    SetStatus(L("✓ «" + e.Name + "» установлен. ", "✓ “" + e.Name + "” installed. ") + cleaned +
                        (running ? L("Дота запущена — перезапусти игру, чтобы увидеть шрифт.", "Dota is running — restart the game to see the font.") : L("Запускай Доту!", "Launch Dota!")), false, true);
                }
                else if (lastError.Contains("занят") || lastError.Contains("in use")) SetStatus(lastError, true);
                else SetStatus(L("Не получилось установить шрифт. Нажми «Журнал», чтобы увидеть ошибку.", "Couldn't install the font. Click “Log” to see the error."), true);
            }
            catch (Exception ex)
            {
                SetStatus(L("Ошибка: ", "Error: ") + ex.Message, true);
            }
            finally
            {
                busy = false;
                F<Button>("BtnBuild").IsEnabled = true;
                F<ProgressBar>("Busy").Visibility = Visibility.Hidden;
            }
        }

        static readonly string[] OurFiles = { "Radiance-Light", "Reaver-Regular" };

        static List<string> OurFilesIn(string dir)
        {
            var r = new List<string>();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return r;
            foreach (var f in Directory.GetFiles(dir))
            {
                string n = Path.GetFileNameWithoutExtension(f);
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (OurFiles.Any(o => string.Equals(o, n, StringComparison.OrdinalIgnoreCase)) && (ext == ".ttf" || ext == ".otf"))
                    r.Add(f);
            }
            return r;
        }

        // В папке шрифтов должны остаться только Radiance-Light.ttf и Reaver-Regular.ttf.
        // Всё остальное (файлы и подпапки) переносим в резервную копию, а не удаляем.
        int CleanFontsFolder()
        {
            string dir = S.DotaFonts;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
            if (!Regex.IsMatch(dir.TrimEnd('\\'), @"\\panorama\\fonts$", RegexOptions.IgnoreCase))
            {
                Log(L("Папка не похожа на ...\\panorama\\fonts — лишние файлы не трогаю.", "The folder doesn't look like ...\\panorama\\fonts — leaving extra files alone."));
                return 0;
            }
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Radiance-Light.ttf", "Reaver-Regular.ttf" };
            var files = Directory.GetFiles(dir).Where(f => !keep.Contains(Path.GetFileName(f))).ToList();
            var dirs = Directory.GetDirectories(dir).ToList();
            if (files.Count + dirs.Count == 0) return 0;
            string backup = Path.Combine(AppDir, "backup", DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"), "dota-extra");
            Directory.CreateDirectory(backup);
            int n = 0;
            foreach (var f in files)
            {
                try { File.Move(f, Path.Combine(backup, Path.GetFileName(f))); n++; Log(L("  убран: ", "  moved: ") + Path.GetFileName(f)); }
                catch (Exception ex) { Log(L("  не удалось убрать ", "  couldn't move ") + Path.GetFileName(f) + ": " + ex.Message); }
            }
            foreach (var d in dirs)
            {
                try { Directory.Move(d, Path.Combine(backup, Path.GetFileName(d))); n++; Log(L("  убрана папка: ", "  moved folder: ") + Path.GetFileName(d)); }
                catch (Exception ex) { Log(L("  не удалось убрать папку ", "  couldn't move folder ") + Path.GetFileName(d) + ": " + ex.Message); }
            }
            return n;
        }

        string MoveToBackup(List<string> files, string tag)
        {
            string dir = Path.Combine(AppDir, "backup", DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"), tag);
            Directory.CreateDirectory(dir);
            foreach (var f in files) File.Move(f, Path.Combine(dir, Path.GetFileName(f)));
            return dir;
        }

        void AskRestore()
        {
            var files = OurFilesIn(S.DotaFonts);
            if (files.Count == 0) { SetStatus(L("В папке игры нет заменённых шрифтов — там уже стандартный.", "No replaced fonts in the game folder — the default font is already in use."), false); return; }
            ShowDialog(L("Вернуть стандартный шрифт Доты?", "Restore the default Dota font?"),
                L("Файлы Radiance-Light и Reaver-Regular будут убраны из папки игры (копия сохранится). Твоя библиотека не изменится.",
                  "Radiance-Light and Reaver-Regular will be removed from the game folder (a backup is kept). Your library won't change."),
                L("Вернуть", "Restore"), null, _ =>
                {
                    try
                    {
                        MoveToBackup(files, "dota");
                        S.InstalledId = "";
                        SaveSettings();
                        RefreshLibrary(cur == null ? null : cur.Id);
                        SetStatus(L("✓ Стандартный шрифт вернётся после перезапуска Доты.", "✓ The default font will be back after you restart Dota."), false, true);
                    }
                    catch (Exception ex) { SetStatus(L("Не получилось: ", "Failed: ") + ex.Message + L(" (закрой Доту и попробуй снова)", " (close Dota and try again)"), true); }
                });
        }

        string CoreFontsDir()
        {
            if (string.IsNullOrEmpty(S.DotaFonts)) return null;
            var m = Regex.Match(S.DotaFonts, @"^(.*)\\dota\\panorama\\fonts\\?$", RegexOptions.IgnoreCase);
            return m.Success ? Path.Combine(m.Groups[1].Value, @"core\panorama\fonts") : null;
        }

        // Лишнее в папке dota\panorama\fonts: всё, кроме Radiance-Light.ttf и Reaver-Regular.ttf.
        List<string> ExtraInFontsFolder()
        {
            var r = new List<string>();
            string dir = S.DotaFonts;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return r;
            if (!Regex.IsMatch(dir.TrimEnd('\\'), @"\\panorama\\fonts$", RegexOptions.IgnoreCase)) return r;
            try
            {
                foreach (var f in Directory.GetFiles(dir))
                {
                    string n = Path.GetFileName(f);
                    if (!n.Equals("Radiance-Light.ttf", StringComparison.OrdinalIgnoreCase) &&
                        !n.Equals("Reaver-Regular.ttf", StringComparison.OrdinalIgnoreCase)) r.Add(n);
                }
                foreach (var d in Directory.GetDirectories(dir)) r.Add(Path.GetFileName(d) + "\\");
            }
            catch { }
            return r;
        }

        void CheckCoreConflict()
        {
            var core = OurFilesIn(CoreFontsDir());
            var extra = ExtraInFontsFolder();
            var bar = F<Border>("WarnBar");
            if (core.Count == 0 && extra.Count == 0) { bar.Visibility = Visibility.Collapsed; return; }
            var msg = new List<string>();
            if (extra.Count > 0)
                msg.Add(L("В папке шрифтов игры лишние файлы: ", "Extra files in the game's font folder: ") + string.Join(", ", extra.Take(5)) +
                        (extra.Count > 5 ? L(" и ещё ", " and ") + (extra.Count - 5) + L("", " more") : "") +
                        L(". Чтобы шрифт заработал, там должны остаться только Radiance-Light.ttf и Reaver-Regular.ttf.", ". For the font to work, only Radiance-Light.ttf and Reaver-Regular.ttf may stay there."));
            if (core.Count > 0)
                msg.Add(L("В папке game\\core\\panorama\\fonts лежат старые замены шрифта (", "Old font replacements found in game\\core\\panorama\\fonts (") +
                        string.Join(", ", core.Select(Path.GetFileName)) + L("). Из-за них игра может показывать не тот шрифт.", "). Because of them the game may show the wrong font."));
            F<TextBlock>("WarnText").Text = string.Join("\n", msg);
            bar.Visibility = Visibility.Visible;
        }

        void FixCoreConflict()
        {
            try
            {
                var files = OurFilesIn(CoreFontsDir());
                if (files.Count > 0) MoveToBackup(files, "core");
                int moved = CleanFontsFolder();
                CheckCoreConflict();
                if (F<Border>("WarnBar").Visibility == Visibility.Visible)
                    SetStatus(L("Часть файлов убрать не получилось — закрой Доту и попробуй снова. Подробности в журнале.", "Some files couldn't be moved — close Dota and try again. See the log for details."), true);
                else
                    SetStatus(L("✓ Лишние файлы убраны (копия сохранена в папке программы).", "✓ Extra files removed (backed up in the app folder)."), false, true);
            }
            catch (Exception ex) { SetStatus(L("Не получилось: ", "Failed: ") + ex.Message + L(" (закрой Доту и попробуй снова)", " (close Dota and try again)"), true); }
        }

        // ================= папка игры =================
        void RefreshPath()
        {
            var t = F<TextBlock>("DotaPathText");
            bool ok = !string.IsNullOrEmpty(S.DotaFonts) && Directory.Exists(Path.GetDirectoryName(S.DotaFonts));
            if (!ok) { t.Text = L("не найдена — укажи папку «dota 2 beta»", "not found — select the “dota 2 beta” folder"); t.Foreground = new SolidColorBrush(Red); t.ToolTip = null; return; }
            int i = S.DotaFonts.IndexOf("dota 2 beta", StringComparison.OrdinalIgnoreCase);
            t.Text = i > 0 ? "…\\" + S.DotaFonts.Substring(i) : S.DotaFonts;
            t.ToolTip = S.DotaFonts;
            t.Foreground = new SolidColorBrush(Color.FromRgb(0xED, 0xED, 0xED));
        }

        void ChangePath()
        {
            string start = string.IsNullOrEmpty(S.DotaFonts) ? null : S.DotaFonts;
            string p = FolderPicker.Pick(new WindowInteropHelper(W).Handle, L("Укажи папку «dota 2 beta» (или сразу game\\dota\\panorama\\fonts)", "Select the “dota 2 beta” folder (or game\\dota\\panorama\\fonts directly)"), start);
            if (p == null) return;
            if (Directory.Exists(Path.Combine(p, @"game\dota\panorama"))) p = Path.Combine(p, @"game\dota\panorama\fonts");
            else if (Directory.Exists(Path.Combine(p, @"dota\panorama"))) p = Path.Combine(p, @"dota\panorama\fonts");
            else if (Directory.Exists(Path.Combine(p, "panorama")) && Path.GetFileName(p).Equals("dota", StringComparison.OrdinalIgnoreCase)) p = Path.Combine(p, @"panorama\fonts");
            S.DotaFonts = p.TrimEnd('\\');
            SaveSettings();
            RefreshPath();
            CheckCoreConflict();
        }

        static string FindDotaGame()
        {
            var libs = new List<string>();
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    var steam = k == null ? null : k.GetValue("SteamPath") as string;
                    if (steam != null)
                    {
                        steam = steam.Replace('/', '\\');
                        libs.Add(steam);
                        var vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
                        if (File.Exists(vdf))
                            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                                libs.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
                    }
                }
            }
            catch { }
            libs.Add(@"C:\Program Files (x86)\Steam");
            foreach (var l in libs)
            {
                var g = Path.Combine(l, @"steamapps\common\dota 2 beta\game");
                if (Directory.Exists(Path.Combine(g, "dota"))) return g;
            }
            return null;
        }

        // ================= статус, лог, диалоги =================
        void SetStatus(string text, bool warn, bool success = false)
        {
            var t = F<TextBlock>("StatusText");
            if (string.IsNullOrEmpty(text))
            {
                text = cur == null ? L("Добавь шрифт, чтобы начать.", "Add a font to get started.") : L("Настрой шрифт и нажми «Установить».", "Adjust the font and click “Install”.");
            }
            t.Text = text;
            t.Foreground = new SolidColorBrush(warn ? Color.FromRgb(0xF0, 0xA4, 0x97) : success ? Color.FromRgb(0x6F, 0xCF, 0x8E) : Color.FromRgb(0xED, 0xED, 0xED));
            Log(text);
        }

        void Log(string line)
        {
            var box = F<TextBox>("Log");
            if (box.Text.Length > 0) box.AppendText("\r\n");
            box.AppendText(line);
            box.ScrollToEnd();
        }

        void ToggleLog()
        {
            var p = F<Border>("LogPanel");
            bool show = p.Visibility != Visibility.Visible;
            p.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            F<Button>("BtnShowLog").Content = show ? L("Скрыть журнал", "Hide log") : L("Журнал", "Log");
        }

        void ShowDialog(string title, string text, string ok, string input, Action<string> onOk)
        {
            F<TextBlock>("OvTitle").Text = title;
            F<TextBlock>("OvText").Text = text;
            F<Button>("OvOk").Content = ok;
            var tb = F<TextBox>("OvInput");
            tb.Visibility = input != null ? Visibility.Visible : Visibility.Collapsed;
            tb.Text = input ?? "";
            overlayOk = onOk;
            F<Grid>("Overlay").Visibility = Visibility.Visible;
            F<Grid>("MainRoot").IsEnabled = false;
            if (input != null) { tb.Focus(); tb.SelectAll(); } else F<Button>("OvCancel").Focus();
        }

        void CloseOverlay(bool ok)
        {
            F<Grid>("Overlay").Visibility = Visibility.Collapsed;
            F<Grid>("MainRoot").IsEnabled = true;
            var a = overlayOk;
            overlayOk = null;
            if (ok && a != null) a(F<TextBox>("OvInput").Text);
        }

        void ShowAbout(bool show)
        {
            F<Grid>("AboutOverlay").Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            F<Grid>("MainRoot").IsEnabled = !show;
            if (show) F<Button>("BtnAboutClose").Focus();
        }

        void OpenFolder(string f)
        {
            if (!string.IsNullOrEmpty(f) && Directory.Exists(f)) Process.Start("explorer.exe", Q(f));
            else SetStatus(L("Папка ещё не создана.", "The folder doesn't exist yet."), true);
        }

        static void OpenUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        void EnableDarkTitleBar()
        {
            try
            {
                var h = new WindowInteropHelper(W).Handle;
                int on = 1;
                if (DwmSetWindowAttribute(h, 20, ref on, 4) != 0) DwmSetWindowAttribute(h, 19, ref on, 4);
                int caption = 0x00150F0D;
                DwmSetWindowAttribute(h, 35, ref caption, 4);
            }
            catch { }
        }
    }

    // ====== современный выбор папки ======
    static class FolderPicker
    {
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        class FileOpenDialogRCW { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint c, IntPtr spec);
            void SetFileTypeIndex(uint i);
            void GetFileTypeIndex(out uint i);
            void Advise(IntPtr sink, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint fos);
            void GetOptions(out uint fos);
            void SetDefaultFolder(IShellItem si);
            void SetFolder(IShellItem si);
            void GetFolder(out IShellItem si);
            void GetCurrentSelection(out IShellItem si);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem si);
            void AddPlace(IShellItem si, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string ext);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr filter);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem si);
            void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
            void GetAttributes(uint mask, out uint attrs);
            void Compare(IShellItem si, uint hint, out int order);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, out IShellItem item);

        public static string Pick(IntPtr owner, string title, string initial)
        {
            var dlg = (IFileDialog)new FileOpenDialogRCW();
            try
            {
                uint opts;
                dlg.GetOptions(out opts);
                dlg.SetOptions(opts | 0x20 | 0x40);
                dlg.SetTitle(title);
                if (!string.IsNullOrEmpty(initial))
                {
                    string dir = initial;
                    while (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) dir = Path.GetDirectoryName(dir);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        try
                        {
                            var iid = typeof(IShellItem).GUID;
                            IShellItem si;
                            SHCreateItemFromParsingName(dir, IntPtr.Zero, ref iid, out si);
                            dlg.SetFolder(si);
                        }
                        catch { }
                    }
                }
                if (dlg.Show(owner) != 0) return null;
                IShellItem res;
                dlg.GetResult(out res);
                string path;
                res.GetDisplayName(0x80058000, out path);
                return path;
            }
            finally { Marshal.ReleaseComObject(dlg); }
        }
    }
}
