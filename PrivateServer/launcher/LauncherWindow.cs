using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

/// <summary>A line in the list: a mod, the launcher itself, or a switch inside a mod (<see cref="Part"/>).</summary>
public sealed class Row : INotifyPropertyChanged
{
    private bool _on;
    public string Id;
    /// <summary>What Update, Install or Replace gets from the website. Null when there is nothing to get.</summary>
    public ReleaseFile File;
    public FileState Found = FileState.Current;
    public bool Part, Switch, Fixed, Removable;
    public string Name { get; set; }
    public string About { get; set; }
    public string Version { get; set; }
    public string State { get; set; }
    /// <summary>The colour of State, by its name in Look.cs.</summary>
    public string Tone;
    public Brush Brush { get { return Tone == null ? null : Paint(Tone); } }
    /// <summary>Gives the brush of a colour in the theme of now.</summary>
    public static Func<string, Brush> Paint;
    public bool CanSwitch { get; set; }
    public string Action { get { return Found == FileState.Missing ? "Install" : Found == FileState.Different ? "Replace" : "Update"; } }
    public string ActionName { get { return Action + " " + Name; } }
    public string RemoveName { get { return "Remove " + Name; } }
    public Thickness Margin { get { return new Thickness(Part ? 22 : 0, 0, 0, 0); } }
    public double Height { get { return Part ? 22 : 36; } }
    public FontWeight Weight { get { return Part ? FontWeights.Normal : FontWeights.SemiBold; } }
    public Visibility HasDetails { get { return If(!Part); } }
    public Visibility HasAction { get { return If(File != null); } }
    public Visibility HasRemove { get { return If(Removable); } }
    public Visibility HasSwitch { get { return If(Switch); } }
    public Visibility IsFixed { get { return If(Fixed); } }
    private static Visibility If(bool shown) { return shown ? Visibility.Visible : Visibility.Collapsed; }
    public bool On { get { return _on; } set { if (_on == value) return; _on = value; if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("On")); } }
    public event PropertyChangedEventHandler PropertyChanged;
}

/// <summary>What the player did with the window.</summary>
internal enum Choice { Close, Play, Restart }

/// <summary>The window before the game starts. Window.xaml has the look. Everything slow runs beside the window.</summary>
internal sealed class LauncherWindow
{
    private const string Qol = "PhasmophobiaQOL";
    /// <summary>The same for the switches inside a mod. PhasmophobiaQOL/parts.json has them for the release.</summary>
    private static readonly List<ReleasePart> QolParts = new List<ReleasePart>
    {
        new ReleasePart { id = "GhostBookOrderMod", name = "Ghost Book Order", on = true }, new ReleasePart { id = "NavMeshFixer", name = "Ghost Walking Fix", on = true },
        new ReleasePart { id = "PrestigeButtonHider", name = "Prestige Button Hider", on = true }, new ReleasePart { id = "RealisticSound", name = "Realistic Sound", on = false },
        new ReleasePart { id = "CameraScreens", name = "Faster Cameras", on = true }, new ReleasePart { id = "SmootherFrames", name = "Smoother Frames", on = true }
    };

    /// <summary>Names for the first start without internet. After that the release has them.</summary>
    private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { "PrivateServer", "Private Server" }, { "ModManager", "Mod Manager" }, { "OfflineBypass", "Offline Bypass" }, { "CustomGhosts", "Custom Ghosts" }, { "CustomCassettes", "Custom Cassettes" },
        { "GhostBookOrderMod", "Ghost Book Order" }, { "GhostHuntingSong", "Ghost Hunting Song" }, { "NavMeshFixer", "NavMesh Fixer" }, { "MapMaker", "Map Maker" },
        { Qol, "Phasmophobia QOL" }, { "RealisticSound", "Realistic Sound" }, { "CameraScreens", "Faster Cameras" }, { "SmootherFrames", "Smoother Frames" }, { "SmootherMultiplayer", "Smoother Multiplayer" },
        { "PhasmophobiaHelper", "Phasmophobia Helper" }, { "TwitchIntegration", "Twitch Integration" }, { "PrestigeButtonHider", "Prestige Button Hider" }, { "GhostAIDebug", "Ghost AI Debug" }
    };

    private readonly string _game, _modded;
    private readonly Updates _updates;
    private readonly Toggles _toggles;
    private readonly ServerAddress _server;
    private readonly Window _window;
    private readonly Button _play, _update, _normal;
    private List<Row> _rows = new List<Row>();
    /// <summary>The new manual, if there is one. It comes along with any update, and is never an update by itself.</summary>
    private List<ReleaseFile> _manual = new List<ReleaseFile>();
    private Look _look;
    private List<Row> _songRows = new List<Row>();
    private Release _release;
    private Action _yes;
    private Choice _choice = Choice.Close;
    private bool _busy, _blocked, _warned, _forced;
    private int _serverCheck;
    /// <summary>The website and the server are asked at most once per 30 seconds. Until then a check uses the last answer, and the player doesn't notice.</summary>
    private readonly Limit _serverLimit = new Limit(TimeSpan.FromSeconds(30));
    private Limit _websiteLimit = new Limit(TimeSpan.FromSeconds(30));
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private DispatcherTimer _retry;
    /// <summary>Checks for updates that aren't done yet.</summary>
    private int _checks;
    private int _updateCheck;
    private bool _checkFailed, _reloading, _addressSaved;
    /// <summary>The player already answered whether to trust this signer. A reload asks again.</summary>
    private string _asked;

    public LauncherWindow(string game, string modded, Updates updates)
    {
        _game = game;
        _modded = modded;
        _updates = updates;
        _toggles = new Toggles(modded);
        _server = new ServerAddress(modded);
        using (Stream xaml = Resource("Window.xaml")) _window = (Window)XamlReader.Load(xaml);
        _window.Height = Math.Min(_window.Height, SystemParameters.WorkArea.Height);
        LoadFonts();
        Row.Paint = Colour;
        Paint(Look.Read(modded));
        Get<TextBlock>("Version").Text = ModShared.PackVersion.Number;
        _window.Icon = Picture("logo.png");
        _play = Get<Button>("Play");
        _update = Get<Button>("Update");
        _normal = Get<Button>("Normal");

        _play.Click += delegate { Play(); };
        _normal.Click += delegate { PlayWithoutMods(); };
        Get<Button>("ShowSettings").Click += delegate { OpenSettings(); };
        Get<Button>("SaveAddress").Click += delegate { SaveAddress(); };
        AddThemes();
        _update.Click += delegate { Install(_rows.Where(r => r.Found == FileState.Old && r.File != null).Select(r => r.File), null); };
        Get<Button>("DialogOk").Click += delegate { CloseDialog(); };
        Get<Button>("DialogYes").Click += delegate { Action yes = _yes; CloseDialog(); yes(); };
        Get<Button>("Reload").Click += delegate { if (!_reloading) { _asked = null; Reload(); Blink(); } };
        Get<Button>("Reinstall").Click += delegate { Reinstall(); };
        Get<ItemsControl>("Mods").AddHandler(Button.ClickEvent, new RoutedEventHandler(RowClick));
        Get<ItemsControl>("ArchiveList").AddHandler(Button.ClickEvent, new RoutedEventHandler(ArchiveClick));
        Get<ItemsControl>("SongList").AddHandler(Button.ClickEvent, new RoutedEventHandler(SongClick));
        Get<Button>("AllSongs").Click += delegate { InstallSongs(_songRows.Where(r => r.File != null).Select(r => r.File).ToList()); };
        Get<Button>("ShowSongs").Click += delegate { OpenSongs(); };
        Get<Button>("MoreNews").Click += delegate { OpenNews(); };
        Get<Button>("ShowArchive").Click += delegate { OpenArchive(); };
        Get<Button>("Manual").Click += delegate { Open("Manual.html", "The manual is missing. It comes back with an update."); };
        Get<Button>("Log").Click += delegate { Open(@"MelonLoader\Latest.log", "There is no log yet. It is made when the modded game starts."); };
        Get<Button>("Songs").Click += delegate { Directory.CreateDirectory(Path.Combine(_modded, @"UserData\CustomCassettes")); Open(@"UserData\CustomCassettes", ""); };
        Get<Button>("EditServer").Click += delegate { EditServer(); };
        Get<Button>("SaveServer").Click += delegate { SaveServer(); };
        EnterSaves("ServerBox", "SaveServer");
        EnterSaves("AddressBox", "SaveAddress");
        _window.Closing += delegate(object s, CancelEventArgs e)
        {
            if (!_busy) return;
            e.Cancel = true;
            Say("Still updating", "Wait until the update is done.");
        };
        _window.SourceInitialized += delegate { TitleBar(); };
        _window.ContentRendered += delegate { _window.Activate(); };

        ShowMods(_updates.FromLastTime(), null);
        Reload();
    }

    public Choice Show()
    {
        new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }.Run(_window);
        return _choice;
    }

    // ---- reload ----

    /// <summary>Looks at everything again: the game, the server, the installed mods and the website.</summary>
    private void Reload()
    {
        _reloading = true;
        CheckGame();
        if (_serverLimit.Take(_clock.Elapsed)) CheckServer();
        CheckUpdates();
        Turn();
    }

    /// <summary>Turns the arrow of the button, always in whole turns, until the check is done.</summary>
    private void Turn()
    {
        var turn = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.7));
        turn.Completed += delegate { if (_checks > 0) Turn(); else _reloading = false; };
        Get<RotateTransform>("ReloadTurn").BeginAnimation(RotateTransform.AngleProperty, turn);
    }

    /// <summary>The page dims for a moment, so a reload shows even when nothing changed.</summary>
    private void Blink()
    {
        Get<StackPanel>("Body").BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0.5, TimeSpan.FromSeconds(0.25)) { AutoReverse = true });
    }

    // ---- small helpers ----

    private T Get<T>(string name) { return (T)_window.FindName(name); }
    private Brush Colour(string name) { return (Brush)_window.FindResource(name); }
    private static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }
    private void Visible(string name, bool visible) { Get<FrameworkElement>(name).Visibility = visible ? Visibility.Visible : Visibility.Collapsed; }

    /// <summary>Does the work beside the window, then shows the result in it. The result is null when there was a problem.</summary>
    private void Beside<T>(Func<T> work, Action<T, Exception> show)
    {
        new Thread(() =>
        {
            T result = default(T);
            Exception problem = null;
            try { result = work(); }
            catch (Exception ex) { problem = ex; }
            _window.Dispatcher.BeginInvoke((Action)(() => show(result, problem)));
        }) { IsBackground = true }.Start();
    }

    /// <summary>In a text field, Enter saves it instead of starting the game.</summary>
    private void EnterSaves(string box, string button)
    {
        var save = Get<Button>(button);
        Get<TextBox>(box).GotKeyboardFocus += delegate { _play.IsDefault = false; save.IsDefault = true; };
        Get<TextBox>(box).LostKeyboardFocus += delegate { save.IsDefault = false; _play.IsDefault = true; };
    }

    private void Hint(string name, string text, string colour)
    {
        Get<TextBlock>(name).Text = text;
        Get<TextBlock>(name).SetResourceReference(TextBlock.ForegroundProperty, colour);
    }

    private bool Try(string title, Action action)
    {
        try { action(); return true; }
        catch (Exception ex) { Say(title, ex.Message); return false; }
    }

    private void Say(string title, string text) { Dialog(title, text, null, null, "OK"); }

    /// <summary>A question. Nothing happens unless the player clicks the button with "yes" on it.</summary>
    private void Ask(string title, string text, string yes, string no, Action action) { Dialog(title, text, yes, action, no); }

    private void Dialog(string title, string text, string yes, Action action, string close)
    {
        Get<TextBlock>("DialogTitle").Text = title;
        Get<TextBlock>("DialogText").Text = text;
        Get<DockPanel>("Main").IsEnabled = false;
        _yes = action;
        Button ok = Get<Button>("DialogOk"), agree = Get<Button>("DialogYes");
        ok.Content = close;
        agree.Content = yes;
        ok.Style = (Style)_window.FindResource("Button");
        agree.Style = (Style)_window.FindResource("MainButton");
        Get<TextBlock>("DialogTitle").SetResourceReference(TextBlock.ForegroundProperty, "Text");
        Visible("DialogYes", yes != null);
        Visible("Dialog", true);
        _play.IsDefault = false;
        ok.IsCancel = true;
        ok.IsDefault = yes == null;
        agree.IsDefault = yes != null;
        (yes == null ? ok : agree).Focus();
    }

    private void CloseDialog()
    {
        Button ok = Get<Button>("DialogOk"), agree = Get<Button>("DialogYes");
        ok.IsDefault = ok.IsCancel = agree.IsDefault = false;
        Visible("Dialog", false);
        Get<DockPanel>("Main").IsEnabled = true;
        _play.IsDefault = true;
        _play.Focus();
    }

    private void Open(string path, string missing)
    {
        string full = Path.Combine(_modded, path);
        if (!File.Exists(full) && !Directory.Exists(full)) Say("Not found", missing);
        else Try("This can't be opened", () => { using (Process.Start(full)) { } });
    }

    private void Dot(string part, string colour, string text)
    {
        Get<Ellipse>(part + "Dot").SetResourceReference(Shape.FillProperty, colour);
        Get<TextBlock>(part + "Text").Text = text;
    }

    // ---- game ----

    private void CheckGame()
    {
        Beside(() => Tuple.Create(ModFiles.GameVersion(_game), !GameCheck.Needed(_modded) || GameCheck.IsChecked(_game, _modded)), (found, problem) =>
        {
            _blocked = problem != null || !found.Item2;
            string version = found == null || found.Item1 == "" ? "Phasmophobia" : "Phasmophobia " + found.Item1;
            Dot("Game", _blocked ? "Bad" : "Ok", problem != null ? "Can't be checked" : _blocked ? version + " isn't checked with these mods" : version);
            Get<TextBlock>("GameHelp").Text = problem != null ? problem.Message
                : "Modded mode is off to keep your account safe, but you can play without mods. If Steam has no update waiting for Phasmophobia, the mods need one: look under Mods below, or try again later.";
            Visible("GameHelp", _blocked);
            Buttons();
        });
    }

    private void Play()
    {
        if (!Try("Already running", Game.ThrowWhenRunning)) return;
        _choice = Choice.Play;
        _window.Close();
    }

    private void PlayWithoutMods()
    {
        if (Try("The normal game wasn't started", () => Game.PlayWithoutMods(_game, _modded, address => { using (Process.Start(address)) { } }))) _window.Close();
    }

    private void Buttons()
    {
        int old = _rows.Count(r => r.Found == FileState.Old && r.File != null);
        // Offline Bypass may be about to be installed, so wait for the website's answer.
        _play.IsEnabled = !_busy && !_blocked && !(_checks > 0 && _updates.MissesBypass);
        _normal.IsEnabled = !_busy;
        Get<Button>("Reload").IsEnabled = !_busy;
        _update.IsEnabled = !_busy && old > 0;
        _update.Content = _busy ? "Busy..." : old > 1 ? "Update all (" + old + ")" : old == 1 ? "Update" : "No updates";
    }

    // ---- server ----

    private void CheckServer()
    {
        int check = ++_serverCheck;
        string address = "", problem = null, host = "";
        int port = 0;
        try
        {
            address = _server.Read();
            if (address != "") problem = ServerAddress.Check(address, out host, out port);
        }
        catch (Exception) { problem = "PrivateServer.json can't be read"; }
        if (problem != null) Dot("Server", "Bad", "Can't be used: " + problem);
        else if (address == "") Dot("Server", "Warn", "Not set, so you can only play alone");
        if (problem != null || address == "") return;
        Dot("Server", "Muted", address + ", checking...");
        Beside(() => ServerAddress.Answers(host, port, 4000), (answers, failed) =>
        {
            if (check == _serverCheck) Dot("Server", answers ? "Ok" : "Warn", address + (answers ? " answers" : " doesn't answer"));
        });
    }

    private void EditServer()
    {
        bool open = Get<FrameworkElement>("ServerEditor").Visibility != Visibility.Visible;
        Visible("ServerEditor", open);
        Get<Button>("EditServer").Content = open ? "Cancel" : "Change";
        if (!open) return;
        var box = Get<TextBox>("ServerBox");
        try { box.Text = _server.Read(); }
        catch (Exception) { box.Text = ""; }
        Hint("ServerHint", "Paste the whole invite from the person who runs the server, like exampledomain.com:16311#password.code. Empty means you play alone." + (_server.HasPassword ? " A password is saved." : ""), "Muted");
        box.Focus();
        box.SelectAll();
    }

    private void SaveServer()
    {
        string problem;
        try { problem = _server.Save(Get<TextBox>("ServerBox").Text); }
        catch (Exception ex) { problem = ex.Message; }
        if (problem != null)
        {
            Hint("ServerHint", "Not saved: " + problem + ".", "Bad");
            return;
        }
        EditServer();
        CheckServer();
    }

    // ---- settings ----

    private void OpenSettings()
    {
        bool open = Get<FrameworkElement>("Settings").Visibility != Visibility.Visible;
        Visible("Settings", open);
        if (!open) return;
        Get<TextBox>("AddressBox").Text = _updates.Address;
        AddressHint();
        _window.UpdateLayout();
        Get<FrameworkElement>("Settings").BringIntoView();
    }

    private void AddressHint() { Hint("AddressHint", "The web address of somebody who shares these mods. Empty: no updates.", "Muted"); }

    private void AddThemes()
    {
        string now = Look.Read(_modded);
        for (int i = 0; i < Look.Ids.Length; i++)
        {
            string id = Look.Ids[i];
            var choice = new RadioButton { Content = Look.Names[i], IsChecked = id == now, Style = (Style)_window.FindResource("Theme") };
            choice.Checked += delegate { ChooseTheme(id); };
            Get<StackPanel>("Themes").Children.Add(choice);
        }
    }

    private void ChooseTheme(string id)
    {
        Paint(id);
        foreach (string list in new[] { "Mods", "ArchiveList", "SongList" }) Get<ItemsControl>(list).Items.Refresh();
        Try("The theme can't be saved", () => Look.Save(_modded, id));
    }

    private void SaveAddress()
    {
        string problem, before = _updates.Address;
        try { problem = _updates.SetAddress(Get<TextBox>("AddressBox").Text); }
        catch (Exception ex) { problem = ex.Message.TrimEnd('.'); }
        if (problem != null)
        {
            Hint("AddressHint", "Not saved: " + problem + ".", "Bad");
            return;
        }
        string address = _updates.Address;
        Get<TextBox>("AddressBox").Text = address;
        if (address == "") Hint("AddressHint", "Saved. There are no updates without an address.", "Muted");
        else Hint("AddressHint", "Saved. Checking...", "Muted");
        _addressSaved = address != "";
        _asked = null;
        if (address != before) NoRelease();
        _websiteLimit = new Limit(TimeSpan.FromSeconds(30)); // looks right away
        CheckUpdates();
    }

    /// <summary>What the window shows without a release: only what is installed.</summary>
    private void NoRelease()
    {
        _release = null;
        _checkFailed = false;
        _manual = new List<ReleaseFile>();
        _songRows = new List<Row>();
        Get<TextBlock>("ModsTitle").Text = "Mods";
        foreach (string card in new[] { "News", "SongCard", "Archive", "OldMods" }) Visible(card, false);
        ShowMods(_updates.FromLastTime(), null);
    }

    /// <summary>
    /// The list is signed well, but not by the maker of this launcher. Somebody else's mods can do anything, so this is only
    /// used after a clear yes. Enter and Escape say no.
    /// </summary>
    private void AskOwner(UnknownOwner owner)
    {
        if (_asked == owner.Key || Get<Grid>("Dialog").Visibility == Visibility.Visible) return;
        _asked = owner.Key;
        string place = new Uri(owner.Address).Host;
        Ask(owner.Changed ? "Warning: other owner" : "Do you trust this person?",
            (owner.Changed ? "The mods at " + place + " are signed by somebody else than before. Maybe the address was taken over. Ask the person you got it from before you continue."
                : "The mods at " + place + " aren't from the maker of this launcher.") +
            "\n\nMods can do anything on your PC, such as reading your files and passwords. Only continue if you know and trust the person who shares them.\n\nTheir code: " + owner.Code + "\nAsk them if it is the same.",
            "Trust and continue", "Cancel", () =>
            {
                if (!Try("Not saved", () => _updates.Accept(owner))) return;
                _websiteLimit = new Limit(TimeSpan.FromSeconds(30));
                CheckUpdates();
            });
        NoByDefault();
    }

    // ---- the list of mods ----

    /// <summary>What was found for one file of the release.</summary>
    private sealed class Found { public FileState State; public string Version; }

    /// <summary>
    /// One list with everything: what is installed, with its switch, and what the release has for it. "found" is null while
    /// the website hasn't answered; then only the installed mods show.
    /// </summary>
    private void ShowMods(Release release, Dictionary<ReleaseFile, Found> found)
    {
        var rows = new List<Tuple<int, Row>>(); // with its place: launcher, always on, installed, not installed
        string folder = Path.Combine(_modded, "Mods"), problem = null;
        List<ReleaseFile> files = release == null ? new List<ReleaseFile>() : release.files;
        var installed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string dll in Directory.Exists(folder) ? Directory.GetFiles(folder, "*.dll") : new string[0])
            try
            {
                string version = ModFiles.ModVersion(dll);
                if (version != null) installed[Path.GetFileNameWithoutExtension(dll)] = version; // others aren't ours, such as the loader
            }
            catch (IOException) { }

        foreach (KeyValuePair<string, string> mod in installed)
        {
            string id = mod.Key, name;
            ReleaseFile file = files.FirstOrDefault(f => f.path.Equals("Mods/" + id + ".dll", StringComparison.OrdinalIgnoreCase));
            ReleaseFile newHome = files.FirstOrDefault(f => PartsOf(f).Any(p => p.id.Equals(id, StringComparison.OrdinalIgnoreCase)));
            ReleaseFile archived = release == null ? null : release.archive.FirstOrDefault(f => f.path.Equals("Mods/" + id + ".dll", StringComparison.OrdinalIgnoreCase));
            if (file != null) name = file.name;
            else if (archived != null) name = archived.name;
            else if (newHome != null) name = PartsOf(newHome).First(p => p.id.Equals(id, StringComparison.OrdinalIgnoreCase)).name;
            else if (!Names.TryGetValue(id, out name)) name = id;
            bool required = Updates.Required.Contains(id, StringComparer.OrdinalIgnoreCase);
            var row = new Row { Id = id, Name = name, Version = mod.Value, About = file == null ? name : file.about, Fixed = required, Removable = !required };
            if (newHome != null)
            {
                row.State = "   Old mod: now in " + newHome.name;
                row.Tone = "Warn";
                row.About = "This mod is now part of " + newHome.name + ". Remove the old one.";
            }
            else if (file != null && found != null) Offer(row, file, found[file]);
            else if (file == null && found != null)
            {
                row.State = archived != null ? "   Archived: gets no updates" : "   Not on the website";
                row.Tone = archived != null ? "Warn" : "Muted";
            }
            List<ReleasePart> parts = file != null ? PartsOf(file) : id.Equals(Qol, StringComparison.OrdinalIgnoreCase) ? QolParts : new List<ReleasePart>();
            // An old mod keeps its switch until the mod it is part of now is there with the same one.
            if (!required && parts.Count == 0 && (newHome == null || !installed.ContainsKey(Path.GetFileNameWithoutExtension(newHome.path)))) Switch(row, true, ref problem);
            rows.Add(Tuple.Create(required ? 1 : 2, row));
            foreach (ReleasePart part in parts)
            {
                var inside = new Row { Id = part.id, Name = part.name, About = part.about ?? part.name, Part = true };
                Switch(inside, part.on, ref problem);
                rows.Add(Tuple.Create(2, inside));
            }
        }
        if (found != null)
            foreach (ReleaseFile file in files.Where(f => f.path != Updates.ManualName && !installed.ContainsKey(Path.GetFileNameWithoutExtension(f.path))))
            {
                bool launcher = file.path == Updates.LauncherName;
                if (launcher && found[file].State == FileState.Current) continue;
                var row = new Row { Id = file.id, Name = file.name, About = file.about };
                Offer(row, file, found[file]);
                rows.Add(Tuple.Create(launcher ? 0 : row.Found == FileState.Missing ? 3 : 2, row));
            }

        _rows = Sorted(rows);
        Get<ItemsControl>("Mods").ItemsSource = _rows;
        Get<TextBlock>("ModsText").Text = problem != null ? "The switches are off limits, because UserData\\ModToggles.json can't be read: " + problem
            : installed.Count == 0 ? "No mods are installed." : "Switches count from the next start of the game.";
        Buttons();
    }

    private static List<ReleasePart> PartsOf(ReleaseFile file) { return file.parts ?? new List<ReleasePart>(); }

    /// <summary>By place and then by name, with the switches inside a mod right under it.</summary>
    private static List<Row> Sorted(List<Tuple<int, Row>> rows)
    {
        var groups = new List<Tuple<int, List<Row>>>();
        foreach (Tuple<int, Row> row in rows)
            if (row.Item2.Part) groups[groups.Count - 1].Item2.Add(row.Item2);
            else groups.Add(Tuple.Create(row.Item1, new List<Row> { row.Item2 }));
        return groups.OrderBy(g => g.Item1).ThenBy(g => g.Item2[0].Name, StringComparer.CurrentCultureIgnoreCase).SelectMany(g => g.Item2).ToList();
    }

    /// <summary>What the website has for this row, with a button to get it.</summary>
    private void Offer(Row row, ReleaseFile file, Found found)
    {
        string from = found.Version, to = file.version ?? "";
        row.Version = from == "" || from == to ? to : from + " \u2192 " + to;
        row.Found = found.State;
        if (found.State == FileState.Current) return;
        row.File = file;
        row.State = found.State == FileState.Old ? "   Update" : found.State == FileState.Missing ? "   Not installed" : "   Different build";
        row.Tone = found.State == FileState.Old ? "Ice" : found.State == FileState.Missing ? "Muted" : "Warn";
        if (found.State == FileState.Different) row.About = "Your file was never released, such as a test build. Replace it to get the released one.";
    }

    private void Switch(Row row, bool usual, ref string problem)
    {
        row.Switch = true;
        try { row.On = _toggles.IsOn(row.Id, usual); row.CanSwitch = true; }
        catch (Exception ex) { problem = ex.Message; }
        bool undoing = false;
        row.PropertyChanged += delegate
        {
            if (undoing || Try("The switch can't be saved", () => _toggles.Set(row.Id, row.On))) return;
            undoing = true;
            row.On = !row.On;
            undoing = false;
        };
    }

    private void RowClick(object sender, RoutedEventArgs e)
    {
        var button = e.OriginalSource as Button;
        Row row = button == null ? null : button.DataContext as Row;
        if (row == null) return;
        if ((string)button.CommandParameter == "remove") AskRemove(row);
        else if (row.Found == FileState.Different)
            Ask("Replace " + row.Name + "?", "Your file was never released, such as a test build. It is replaced with the one from the website. A copy stays in UserData\\Launcher\\previous until the next update.",
                "Replace", "Cancel", () => Install(new[] { row.File }, null));
        else Install(new[] { row.File }, null);
    }

    // ---- songs ----

    /// <summary>What was found for the songs, beside the window because reading music files takes a moment.</summary>
    private sealed class SongsFound { public Dictionary<ReleaseSong, FileState> States; public bool ListsMiss; public string Problem; }

    private SongsFound FindSongs(Release release)
    {
        var found = new SongsFound { States = release.songs.ToDictionary(s => s, s =>
        {
            ReleaseFile file = Updates.SongFile(s);
            return s.url != null ? _updates.State(file) : File.Exists(_updates.Target(file)) ? FileState.Current : FileState.Missing;
        }) };
        try { found.ListsMiss = _updates.ListsMiss(release); }
        catch (Exception ex) { found.Problem = ex.Message; }
        return found;
    }

    private void ShowSongs(SongsFound found)
    {
        _songRows = new List<Row>();
        foreach (var song in found.States.OrderBy(s => s.Key.title, StringComparer.CurrentCultureIgnoreCase))
        {
            bool offered = song.Key.url != null && (song.Value == FileState.Missing || song.Value == FileState.Old);
            _songRows.Add(new Row
            {
                Id = song.Key.title, Name = song.Key.title, About = song.Key.title, Found = song.Value, File = offered ? Updates.SongFile(song.Key) : null,
                Version = song.Key.url == null ? "" : (song.Key.size / 1048576.0).ToString("0.0") + " MB   ",
                State = song.Value == FileState.Current ? "Installed" : song.Value == FileState.Different ? "Your own file" : song.Value == FileState.Old ? "Update"
                    : offered ? "Not installed" : "Not on the website: add your own .mp3 with this name",
                Tone = song.Value == FileState.Old ? "Ice" : song.Value == FileState.Current ? "Ok" : "Muted"
            });
        }
        Get<ItemsControl>("SongList").ItemsSource = _songRows;
        int here = _songRows.Count(r => r.Found != FileState.Missing), offers = _songRows.Count(r => r.File != null);
        Get<TextBlock>("SongsText").Text = here + " of " + _songRows.Count + " songs installed, for tapes and the ghost's song. " +
            (found.Problem ?? (found.ListsMiss ? "New light colours and short names can be added; your own stay as they are." : "Their light colours and short names are up to date."));
        Get<Button>("AllSongs").Content = offers > 0 ? "Install all (" + offers + ")" : "Add colours and names";
        Visible("AllSongs", offers > 0 || found.ListsMiss);
        Visible("SongCard", _songRows.Count > 0);
    }

    private void OpenSongs()
    {
        bool open = Get<ItemsControl>("SongList").Visibility != Visibility.Visible;
        Visible("SongList", open);
        Get<Button>("ShowSongs").Content = open ? "Hide" : "Show";
    }

    private void SongClick(object sender, RoutedEventArgs e)
    {
        var button = e.OriginalSource as Button;
        Row row = button == null ? null : button.DataContext as Row;
        if (row != null && row.File != null) InstallSongs(new List<ReleaseFile> { row.File });
    }

    /// <summary>The colours and names come along, so a new song has its lights right away.</summary>
    private void InstallSongs(List<ReleaseFile> songs)
    {
        if (!Try("Light colours and names not added", () => _updates.AddLists(_release))) return;
        if (songs.Count > 0) Install(songs, null);
        else CheckUpdates();
    }

    /// <summary>The old mods of earlier releases, apart from the list, so nobody takes one by accident.</summary>
    private void ShowArchive(Release release)
    {
        var rows = new List<Row>();
        foreach (ReleaseFile file in release.archive.OrderBy(f => f.name, StringComparer.CurrentCultureIgnoreCase))
        {
            bool installed = File.Exists(_updates.Target(file));
            ReleaseFile newHome = NewHome(release, file);
            rows.Add(new Row { Id = file.id, Name = file.name, About = file.about, Version = file.version, File = installed ? null : file, Found = FileState.Missing, Tone = "Muted",
                State = installed ? "   Installed: remove it in the list above" : newHome != null ? "   Newer one is in " + newHome.name : "" });
        }
        Get<ItemsControl>("ArchiveList").ItemsSource = rows;
        Visible("Archive", rows.Count > 0);
    }

    /// <summary>The mod of the release that an old one is part of now, or null.</summary>
    private static ReleaseFile NewHome(Release release, ReleaseFile old)
    {
        return release.files.FirstOrDefault(f => PartsOf(f).Any(p => old.path.Equals("Mods/" + p.id + ".dll", StringComparison.OrdinalIgnoreCase)));
    }

    private void OpenArchive()
    {
        bool open = Get<ItemsControl>("ArchiveList").Visibility != Visibility.Visible;
        Visible("ArchiveList", open);
        Get<Button>("ShowArchive").Content = open ? "Hide" : "Show";
    }

    private void ArchiveClick(object sender, RoutedEventArgs e)
    {
        var button = e.OriginalSource as Button;
        Row row = button == null ? null : button.DataContext as Row;
        if (row != null && row.File != null) AskArchived(row);
    }

    private void AskArchived(Row row)
    {
        ReleaseFile newHome = NewHome(_release, row.File);
        Ask("Warning: this is an old mod", (newHome == null ? "" : "You don't need the old " + row.Name + ": the newer one is in " + newHome.name + ". That one stops working while the old one is installed, and the launcher will keep asking you to reinstall.\n\n") +
            "Old mods get no updates and can cause crashes or clash with your other mods. After a game update, modded mode can stay off until you remove it.",
            "Install anyway", "Cancel", () => Install(new[] { row.File }, null));
        NoByDefault();
    }

    /// <summary>For a question with a warning: Enter cancels, and that button stands out.</summary>
    private void NoByDefault()
    {
        Button ok = Get<Button>("DialogOk"), agree = Get<Button>("DialogYes");
        agree.IsDefault = false;
        agree.Style = (Style)_window.FindResource("Button");
        ok.Style = (Style)_window.FindResource("MainButton");
        ok.IsDefault = true;
        ok.Focus();
        Get<TextBlock>("DialogTitle").SetResourceReference(TextBlock.ForegroundProperty, "Warn");
    }

    private void AskRemove(Row row)
    {
        bool back = _release != null && _release.files.Any(f => f.path.Equals("Mods/" + row.Id + ".dll", StringComparison.OrdinalIgnoreCase));
        bool archived = _release != null && _release.archive.Any(f => f.path.Equals("Mods/" + row.Id + ".dll", StringComparison.OrdinalIgnoreCase));
        bool old = _release != null && _release.files.SelectMany(PartsOf).Any(p => p.id.Equals(row.Id, StringComparison.OrdinalIgnoreCase));
        Ask("Remove " + row.Name + "?", (back ? "You can install it again from this list." : archived ? "It is an old mod. You can still get it back from the archive." : old ? "It is an old mod that is now part of another one." : "It isn't on the website, so this list can't bring it back.") +
            " Its settings stay, and the file is kept in UserData\\Launcher\\removed.", "Remove", "Cancel", () =>
            {
                if (Try("Not removed", () => _updates.Remove(row.Id))) CheckUpdates();
                else ShowMods(_release, null);
            });
    }

    // ---- updates ----

    private void CheckUpdates()
    {
        int check = ++_updateCheck;
        if (_updates.Address == "")
        {
            NoRelease();
            Get<TextBlock>("UpdateText").Text = "No update address set. You can add one in Settings.";
            return;
        }
        bool online = _websiteLimit.Take(_clock.Elapsed);
        Release last = _release;
        if (!online && (last == null || _checkFailed))
        {
            ShowMods(_updates.FromLastTime(), null);
            if (_checkFailed) RetryLater();
            return;
        }
        _checks++;
        Buttons();
        Beside(() =>
        {
            Release release = online ? _updates.Fetch(8000) : last;
            bool accepted = _updates.AcceptGame(release, _game);
            var states = release.files.ToDictionary(f => f, f => new Found { State = _updates.State(f), Version = InstalledVersion(f) });
            return Tuple.Create(release, states, accepted, FindSongs(release));
        }, (found, problem) =>
        {
            _checks--;
            Buttons();
            if (check != _updateCheck) return; // the address was changed meanwhile
            if (online) _checkFailed = problem != null;
            if (_addressSaved) Hint("AddressHint", problem == null ? "Saved. Found release " + found.Item1.number + "." : "Saved, but not working: " + problem.Message.TrimEnd('.') + ".", problem == null ? "Ok" : "Warn");
            _addressSaved = false;
            if (problem != null)
            {
                var stranger = problem as UnknownOwner;
                if (stranger != null) AskOwner(stranger);
                Get<TextBlock>("UpdateText").Text = "Couldn't check for updates: " + problem.Message.TrimEnd('.') + ". You can still play.";
                ShowMods(_updates.FromLastTime(), null);
                return;
            }
            _release = found.Item1;
            if (found.Item3) CheckGame();
            _manual = found.Item2.Where(s => s.Key.path == Updates.ManualName && s.Value.State != FileState.Current).Select(s => s.Key).ToList();
            ShowMods(found.Item1, found.Item2);
            ShowRelease(found.Item1);
            ShowSongs(found.Item4);
            ShowArchive(found.Item1);
            if (!ForceBypass(found.Item1)) WarnOldMods(found.Item1);
        });
    }

    /// <summary>After a failed check, a reload that came too soon still gets its answer from the website, as soon as that may be asked again.</summary>
    private void RetryLater()
    {
        if (_retry != null) return;
        _retry = new DispatcherTimer { Interval = _websiteLimit.Left(_clock.Elapsed) + TimeSpan.FromMilliseconds(50) };
        _retry.Tick += delegate
        {
            _retry.Stop();
            _retry = null;
            if (_checkFailed && !_busy && Get<Grid>("Dialog").Visibility != Visibility.Visible) CheckUpdates();
        };
        _retry.Start();
    }

    private string InstalledVersion(ReleaseFile file)
    {
        string target = _updates.Target(file);
        if (!File.Exists(target)) return "";
        if (file.path.StartsWith("Mods/")) return ModFiles.ModVersion(target) ?? "";
        return file.path.EndsWith(".exe") ? FileVersionInfo.GetVersionInfo(target).ProductVersion.Trim() : "";
    }

    private void ShowRelease(Release release)
    {
        int old = _rows.Count(r => r.Found == FileState.Old && r.File != null);
        Get<TextBlock>("ModsTitle").Text = old == 0 ? "Mods" : old == 1 ? "Mods: 1 update" : "Mods: " + old + " updates";
        Get<TextBlock>("UpdateText").Text = (old == 0 ? "Up to date with release " : "Release ") + release.number + " for Phasmophobia " + release.gameVersion + ".";
        List<ReleaseNotes> history = (release.history ?? new List<ReleaseNotes>()).Where(h => h.notes != null && h.notes.Count > 0).ToList();
        WriteNews("NewsText", history.Take(1));
        WriteNews("OlderNews", history.Skip(1));
        Visible("News", history.Count > 0);
        Visible("MoreNews", history.Count > 1);
    }

    private void WriteNews(string part, IEnumerable<ReleaseNotes> releases)
    {
        var news = Get<TextBlock>(part);
        news.Inlines.Clear();
        foreach (ReleaseNotes notes in releases)
        {
            if (news.Inlines.Count > 0) { news.Inlines.Add(new LineBreak()); news.Inlines.Add(new LineBreak()); }
            news.Inlines.Add(new Run("Release " + notes.number + ", " + notes.date) { FontSize = 12.5 });
            ((Run)news.Inlines.LastInline).SetResourceReference(TextElement.ForegroundProperty, "Muted");
            foreach (string line in notes.notes)
            {
                news.Inlines.Add(new LineBreak());
                news.Inlines.Add(new Run("\u2022 " + line));
            }
        }
    }

    /// <summary>The newest notes always show in full; the button adds those of earlier releases.</summary>
    private void OpenNews()
    {
        bool open = Get<TextBlock>("OlderNews").Visibility != Visibility.Visible;
        Visible("OlderNews", open);
        Get<Button>("MoreNews").Content = open ? "View less" : "View more";
    }

    /// <summary>
    /// Everyone needs Offline Bypass, so it is installed without asking. All other updates come along, because it closes the
    /// game with an old Private Server. Tried once; when it fails, the old loader is still there and the game can be played.
    /// </summary>
    private bool ForceBypass(Release release)
    {
        if (_forced || _busy || !_updates.MissesBypass || !release.files.Any(f => f.path == "Mods/OfflineBypass.dll")) return false;
        if (Process.GetProcessesByName("Phasmophobia").Length > 0) return false;
        _forced = true;
        Install(_rows.Where(r => r.Found == FileState.Old && r.File != null).Select(r => r.File), "Offline Bypass is installed. It lets the game run with mods and replaces the old loader.");
        return true;
    }

    /// <summary>Old separate mods that are now in another one: says so once in front of everything, and above the list until they are gone.</summary>
    private void WarnOldMods(Release release)
    {
        List<ReleasePart> old = _updates.OldMods(release);
        Visible("OldMods", old.Count > 0);
        if (old.Count == 0) return;
        string homes = string.Join(" and ", release.files.Where(f => PartsOf(f).Any(old.Contains)).Select(f => f.name));
        string text = (old.Count == 1 ? "This old mod is" : "These old mods are") + " now part of " + homes + ": " + string.Join(", ", old.Select(p => p.name)) + ".\n\n" +
            "The old mods must be deleted and your mods installed again. The launcher does it for you, and only with the mods: the game, your settings, songs, maps and save stay.";
        Get<TextBlock>("OldModsText").Text = text;
        if (_warned) return;
        _warned = true;
        Ask("Your mods must be reinstalled", text, "Delete old mods and reinstall", "Not now", Reinstall);
    }

    private void Reinstall()
    {
        Release release = _release;
        List<ReleaseFile> files;
        try { files = _updates.ToReinstall(release); }
        catch (Exception ex) { Say("Not reinstalled", ex.Message); return; }
        // A newer launcher comes along, as with every update.
        Install(files.Concat(_rows.Where(r => r.Found == FileState.Old && r.File != null && r.File.path == Updates.LauncherName).Select(r => r.File)),
            "Your old mods are deleted and the new ones are installed. Your old files are kept in UserData\\Launcher.");
    }

    /// <param name="done">Said when it worked; null for nothing.</param>
    private void Install(IEnumerable<ReleaseFile> chosen, string done)
    {
        List<ReleaseFile> files = chosen.Concat(_manual).ToList();
        Busy(true);
        Beside(() =>
        {
            int shown = -1;
            _updates.Install(files, percent =>
            {
                if (percent == shown) return;
                shown = percent;
                _window.Dispatcher.BeginInvoke((Action)(() => Get<Border>("Bar").Width = Get<Grid>("BarRoom").ActualWidth * Math.Min(percent, 100) / 100));
            });
            return true;
        }, (worked, problem) =>
        {
            Busy(false);
            if (problem != null)
            {
                Say("Not updated", problem.Message);
                return;
            }
            if (files.Any(f => f.path == Updates.LauncherName))
            {
                _choice = Choice.Restart; // as the new version
                _window.Close();
                return;
            }
            if (done != null) Say("Done", done);
            CheckUpdates();
        });
    }

    private void Busy(bool busy)
    {
        _busy = busy;
        Get<StackPanel>("Body").IsEnabled = !busy;
        Get<Border>("Bar").Width = 0;
        Visible("BarRoom", busy);
        Buttons();
    }

    // ---- look ----

    private static BitmapImage Picture(string name)
    {
        var picture = new BitmapImage();
        using (Stream stream = Resource(name))
        {
            picture.BeginInit();
            picture.StreamSource = stream;
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.EndInit();
        }
        return picture;
    }

    /// <summary>Windows only loads a program's own fonts from files, so they go in the temp folder first.</summary>
    private void LoadFonts()
    {
        string sans = "Segoe UI", display = "Segoe UI", code = "Consolas";
        try
        {
            string folder = Path.Combine(Path.GetTempPath(), "PhasmophobiaModded-fonts-2");
            Directory.CreateDirectory(folder);
            foreach (string font in new[] { "inter.ttf", "inter-bold.ttf", "mono.ttf", "mono-bold.ttf", "spartan.otf" })
                using (Stream from = Resource(font))
                {
                    var file = new FileInfo(Path.Combine(folder, font));
                    if (file.Exists && file.Length == from.Length) continue; // may be in use by another window
                    using (Stream to = file.Create()) from.CopyTo(to);
                }
            string start = new Uri(folder + "\\").AbsoluteUri + "#";
            sans = start + "Modded Inter, " + sans;
            display = start + "Modded Spartan, " + display;
            code = start + "Modded Mono, " + code;
        }
        catch (IOException) { } // the Windows fonts are fine too
        catch (UnauthorizedAccessException) { }
        _window.Resources["Sans"] = new FontFamily(sans);
        _window.Resources["Display"] = new FontFamily(display);
        _window.Resources["Code"] = new FontFamily(code);
    }

    /// <summary>Gives the whole window the colours of a theme.</summary>
    private void Paint(string theme)
    {
        _look = Look.Of(theme);
        foreach (KeyValuePair<string, int> colour in _look.Colours) _window.Resources[colour.Key] = Solid(255, colour.Value);
        _window.Resources["Shade"] = Solid(200, _look.Colours["Page"]);
        TitleBar();
    }

    private static SolidColorBrush Solid(byte alpha, int colour)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, (byte)(colour >> 16), (byte)(colour >> 8), (byte)colour));
        brush.Freeze();
        return brush;
    }

    /// <summary>The bar above the window, in the colour of the header.</summary>
    private void TitleBar()
    {
        IntPtr handle = new WindowInteropHelper(_window).Handle;
        if (handle == IntPtr.Zero) return; // again when the window opens
        int dark = 1, header = _look.Colours["Surface"], caption = (header & 0xFF) << 16 | header & 0xFF00 | header >> 16; // blue-green-red
        DwmSetWindowAttribute(handle, 20, ref dark, 4);
        DwmSetWindowAttribute(handle, 35, ref caption, 4);
        var noIcon = new TitleBarOptions { Flags = 2, Mask = 2 }; // no icon in the title bar; the taskbar keeps it
        SetWindowThemeAttribute(handle, 1, ref noIcon, 8);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TitleBarOptions { public uint Flags, Mask; }

    [DllImport("uxtheme.dll")]
    private static extern int SetWindowThemeAttribute(IntPtr window, int kind, ref TitleBarOptions options, uint size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

#if TEST
    /// <summary>Saves a picture of the window once the checks had time to finish.</summary>
    public void SavePicture(string file, double scale, string action)
    {
        _window.ShowActivated = false;
        _window.ContentRendered += delegate
        {
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5.5) };
            timer.Tick += delegate
            {
                timer.Stop();
                if (action == "edit") { EditServer(); Get<TextBox>("ServerBox").Text = "photonengine.com"; SaveServer(); }
                if (action == "close" || action == "reinstall" || action == "list") CloseDialog();
                if (action == "reinstall")
                {
                    Reinstall();
                    action = "";
                    timer.Interval = TimeSpan.FromSeconds(4);
                    timer.Start();
                    return;
                }
                if (action == "news") { CloseDialog(); OpenNews(); }
                if (action == "songs") { CloseDialog(); OpenSongs(); _window.UpdateLayout(); Get<FrameworkElement>("SongCard").BringIntoView(); }
                if (action == "songsinstall") { CloseDialog(); action = "songs"; InstallSongs(_songRows.Where(r => r.File != null).Select(r => r.File).ToList()); timer.Start(); return; }
                if (action == "archive" || action == "archivewarning")
                {
                    CloseDialog();
                    OpenArchive();
                    _window.UpdateLayout();
                    Get<FrameworkElement>("Archive").BringIntoView();
                    if (action == "archivewarning") AskArchived(Get<ItemsControl>("ArchiveList").Items.Cast<Row>().First(r => r.File != null));
                }
                if (action == "settings") { CloseDialog(); OpenSettings(); }
                if (action.StartsWith("theme=")) { CloseDialog(); OpenSettings(); ((RadioButton)Get<StackPanel>("Themes").Children[Array.IndexOf(Look.Ids, action.Substring(6))]).IsChecked = true; }
                if (action.StartsWith("address="))
                {
                    CloseDialog();
                    OpenSettings();
                    Get<TextBox>("AddressBox").Text = action.Substring(8);
                    SaveAddress();
                    action = "";
                    timer.Interval = TimeSpan.FromSeconds(3);
                    timer.Start();
                    return;
                }
                if (action == "trust") { _yes(); action = "close"; timer.Interval = TimeSpan.FromSeconds(3); timer.Start(); return; }
                if (action == "dialog") Say("Not updated", "Custom Ghosts could not be replaced, so everything is as it was before: the file is in use.");
                if (action == "bottom" || action == "list") { DependencyObject at = Get<StackPanel>("Body"); while (!(at is ScrollViewer)) at = VisualTreeHelper.GetParent(at); ((ScrollViewer)at).ScrollToEnd(); }
                _window.UpdateLayout();
                var content = (FrameworkElement)_window.Content;
                var picture = new RenderTargetBitmap((int)(content.ActualWidth * scale), (int)(content.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                var background = new DrawingVisual();
                using (DrawingContext draw = background.RenderOpen()) draw.DrawRectangle(_window.Background, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
                picture.Render(background);
                picture.Render(content);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(picture));
                using (FileStream stream = File.Create(file)) png.Save(stream);
                _window.Close();
            };
            timer.Start();
        };
    }
#endif
}
