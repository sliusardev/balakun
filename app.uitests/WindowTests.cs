using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Balakun;
using NAudio.Wave;
using Xunit;
using static Ui;

[Collection("вікно")]
public class WindowTests(Ui ui)
{
    const string Story = "Маленька Мавринка біжить через поле. Вовк дивиться з-за дерева.\r\nСонце сідає за гори.";

    void Speak() { Click(ui.Named<Button>("SpeakButton")); ui.Idle(); }
    void Mark() { Click(ui.Named<Button>("MarkButton")); ui.Idle(); }
    string TextOf(Part p) => ui.Editor.Text[p.Start..p.End];

    // --- збережені тексти --------------------------------------------------------------------

    [WindowFact]
    public void Saved_text_opens_by_click_and_current_work_is_kept() => ui.Run(() =>
    {
        ui.Editor.Text = "Перший текст про ліс.";
        Click(ui.Named<Button>("SaveTextButton"));
        ui.Call("NewText");
        ui.Editor.Text = "Другий текст, ще не збережений.";

        ui.Call("ShowHistory", true);
        Pump(200);
        var list = ui.Named<ListBox>("HistoryList");
        Click(Button(list, "Відкрити"));
        Assert.True(ui.Named<Border>("Viewer").IsVisible);
        Assert.Equal("Перший текст про ліс.", ui.Named<TextBox>("ViewerText").Text);
        Assert.Equal("Другий текст, ще не збережений.", ui.Editor.Text);

        Click(ui.Named<Button>("WorkSavedButton"));
        Assert.Equal("Перший текст про ліс.", ui.Editor.Text);
        Assert.Contains(ui.History.Find(), t => t.Text == "Другий текст, ще не збережений.");
    });

    [WindowFact]
    public void Back_arrow_returns_to_the_same_text() => ui.Run(() =>
    {
        ui.Editor.Text = "Незакінчена думка";
        ui.Call("ShowHistory", true);
        Pump(150);
        Click(ui.Named<Button>("BackButton"));
        Assert.False(ui.Named<DockPanel>("HistoryPage").IsVisible);
        Assert.Equal("Незакінчена думка", ui.Editor.Text);
    });

    [WindowFact]
    public void Deleting_asks_first() => ui.Run(() =>
    {
        ui.Editor.Text = "Не видаляй мене.";
        Click(ui.Named<Button>("SaveTextButton"));
        ui.Call("ShowHistory", true);
        Pump(200);
        var list = ui.Named<ListBox>("HistoryList");
        ui.Modal<Ask>(() => Click(Button(list, "Видалити")), d => Click(Button(d, "Скасувати")));
        Assert.Single(ui.History.Find());
        ui.Modal<Ask>(() => Click(Button(list, "Видалити")), d => Click(Button(d, "Видалити")));
        Assert.Empty(ui.History.Find());
    });

    [WindowFact]
    public void Text_comes_back_with_voice_roles_style_and_music() => ui.Run(() =>
    {
        ui.Editor.Text = "Вовк: Хто там?\r\nМишка: Це я!\r\nВовк: Заходь.";
        ui.Call("AssignVoices");
        ui.Named<ComboBox>("MusicChoice").SelectedIndex = 2;
        Click(ui.Named<RadioButton>("StyleTale"));
        Click(ui.Named<Button>("SaveTextButton"));
        var saved = ui.History.Find().Single();
        ui.Call("NewText");
        Click(ui.Named<RadioButton>("StyleNormal"));
        Assert.Equal(0, ui.Named<ComboBox>("MusicChoice").SelectedIndex);
        ui.Call("OpenSaved", saved);
        Assert.Equal(2, ui.Named<ComboBox>("MusicChoice").SelectedIndex);
        Assert.True(ui.Named<RadioButton>("StyleTale").IsChecked);
        Assert.False(string.IsNullOrEmpty(ui.Window.RoleVoice("вовк")));
        Assert.NotEqual(ui.Window.RoleVoice("вовк"), ui.Window.RoleVoice("мишка"));
    });

    // --- меню -----------------------------------------------------------------------------------

    void Menu(string menu, string item)
    {
        var top = ui.Named<MenuItem>(menu);
        Click(top);
        Assert.True(top.IsSubmenuOpen, "Меню не відкрилося");
        ui.Shot(menu);
        Click(top.Items.OfType<MenuItem>().First(m => m.Header as string == item));
        Assert.False(top.IsSubmenuOpen);
    }

    [WindowFact]
    public void File_menu_works() => ui.Run(() =>
    {
        ui.Editor.Text = "Текст для меню.";
        Menu("FileMenu", "Додати до збережених");
        Assert.Single(ui.History.Find());
        Menu("FileMenu", "Новий текст");
        Assert.Equal("", ui.Editor.Text);
        Menu("FileMenu", "Збережені тексти");
        Assert.True(ui.Named<DockPanel>("HistoryPage").IsVisible);
        ui.Call("ShowHistory", false);
        Pump(100);

        Click(ui.Named<MenuItem>("FileMenu"));
        Assert.Equal(ui.Named<Button>("SaveButton").IsEnabled, ui.Named<MenuItem>("SaveAudioItem").IsEnabled);
        Assert.False(ui.Named<MenuItem>("ChaptersItem").IsEnabled);
        ui.Named<MenuItem>("FileMenu").IsSubmenuOpen = false;
    });

    [WindowFact]
    public void Tools_menu_opens_dictionary_and_settings() => ui.Run(() =>
    {
        // Без клацання: діалог, відкритий із меню неактивного вікна, збиває мишку наступним тестам
        void Choose(string item) => ui.Named<MenuItem>(item).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Click(ui.Named<MenuItem>("ToolsMenu"));
        ui.Shot("ToolsMenu");
        ui.Named<MenuItem>("ToolsMenu").IsSubmenuOpen = false;
        ui.Modal<DictionaryWindow>(() => Choose("DictionaryItem"), _ => { });
        ui.Modal<SettingsWindow>(() => Choose("SettingsItem"), _ => { });
    });

    [WindowFact]
    public void Every_key_from_the_menu_is_known() => ui.Run(() =>
    {
        var keys = new[] { "FileMenu", "ToolsMenu" }.SelectMany(m => ui.Named<MenuItem>(m).Items.OfType<MenuItem>()).Select(m => m.InputGestureText).Where(k => k.Length > 0).ToList();
        Assert.True(keys.Count >= 7);
        foreach (var k in keys)
        {
            var gesture = (System.Windows.Input.KeyGesture)new System.Windows.Input.KeyGestureConverter().ConvertFromInvariantString(k.Replace("Ctrl+,", "Ctrl+OemComma"))!;
            Assert.True(ui.Call("ShortcutFor", gesture.Key, gesture.Modifiers) is Action, k);
        }
        ui.Editor.Text = "Клавіші працюють.";
        ((Action)ui.Call("ShortcutFor", System.Windows.Input.Key.Enter, System.Windows.Input.ModifierKeys.Control)!)();
        ui.Idle();
        Assert.Single(ui.Parts);
    });

    [WindowFact]
    public void Right_button_changes_stress_and_offers_resay() => ui.Run(() =>
    {
        var (stress, resay) = (ui.Named<MenuItem>("StressItem"), ui.Named<MenuItem>("ResayItem"));
        ui.Editor.Text = "Мавринка біжить. Дощ іде.";
        ui.ClickWord("Мавринка", right: true);
        Assert.True(ui.Editor.ContextMenu!.IsOpen);
        Assert.True(stress.IsEnabled);
        Assert.False(resay.IsEnabled);  // ще не озвучено
        ui.Shot("RightButton");
        Click(stress);
        var popup = ui.Named<Popup>("StressPopup");
        Until(() => popup.IsOpen, "вибір наголосу", 5);
        Click(Button(popup.Child, "Маври\u0301нка"));
        Until(() => ui.History.Stresses().Count == 1, "запис у словник");

        Speak();
        ui.ClickWord("Дощ", right: true);
        Assert.False(stress.IsEnabled);  // один склад
        Assert.True(resay.IsEnabled);
        Click(resay);
        var again = ui.Named<Popup>("ResayPopup");
        Until(() => again.IsOpen, "вибір манери", 5);
        Assert.Equal("Дощ іде.", ui.Named<TextBlock>("ResayText").Text);
        again.IsOpen = false;
    });

    // --- голоси ---------------------------------------------------------------------------------

    [WindowFact]
    public void Voice_is_chosen_by_click_and_starred() => ui.Run(() =>
    {
        var list = ui.Named<ListBox>("VoiceList");
        var row = All<ListBoxItem>(list).Skip(1).First();
        Click(row, new Point(120, 12));
        Assert.Equal(((Voice)row.DataContext).Name, ui.Get<Voice>("SelectedVoice").Name);
        int all = list.Items.Count;
        Assert.Equal(29, all);
        ui.Named<ComboBox>("VoiceKind").SelectedIndex = 2;
        Pump(100);
        Assert.InRange(list.Items.Count, 1, all - 1);
        ui.Named<ComboBox>("VoiceKind").SelectedIndex = 0;
        Click(ui.Named<RadioButton>("VoicesOwn"));
        Assert.True(ui.Named<Button>("AddVoiceButton").IsVisible);
    });

    // --- наголоси ----------------------------------------------------------------------------------

    [WindowFact]
    public void Corrected_stress_is_remembered_for_every_text() => ui.Run(() =>
    {
        ui.Editor.Text = "Мавринка біжить. Мавринка сміється.";
        Mark();
        var popup = ui.Named<Popup>("StressPopup");
        ui.ClickWord("Мав".Insert(2, "\u0301"));
        Assert.True(popup.IsOpen);
        Click(Button(popup.Child, "Маври\u0301нка"));
        Until(() => ui.History.Stresses().Count == 1, "запис у словник");
        Pump(100);
        Assert.Equal(2, Plain(ui.Editor.Text).Split("Маври+нка").Length - 1);
        Assert.False(popup.IsOpen);

        ui.Call("NewText");
        ui.Editor.Text = "Мавринка вдома.";
        Mark();
        Assert.StartsWith("Маври+нка", Plain(ui.Editor.Text));
    });

    [WindowFact]
    public void Word_with_two_meanings_changes_only_here() => ui.Run(() =>
    {
        ui.Editor.Text = "Старий замок стоїть на горі.";
        Mark();
        ui.ClickWord("за\u0301мок");
        var options = ui.Named<WrapPanel>("StressOptions");
        Assert.Contains(All<TextBlock>(options), t => t.Text == "на дверях");
        Click(options.Children.Cast<Button>().Last());
        Until(() => ui.Hint.Contains("лише тут"), "підказку");
        Assert.Contains("замо+к", Plain(ui.Editor.Text));
        Assert.Empty(ui.History.Stresses());
    });

    [WindowFact]
    public void Dictionary_adds_and_forgets_words() => ui.Run(() =>
        ui.Modal<DictionaryWindow>(() => new DictionaryWindow(ui.History).ShowDialog(), d =>
        {
            All<TextBox>(d).First().Text = "Чугайстер";
            Pump(100);
            Click(Button(d, "Чуга\u0301йстер"));
            Assert.Equal(["чуга\u0301йстер"], ui.History.Stresses());
        }));

    // --- озвучення -------------------------------------------------------------------------------------

    [WindowFact]
    public void Every_sentence_is_highlighted_while_it_sounds() => ui.Run(() =>
    {
        ui.Editor.Text = Story;
        Speak();
        Assert.Equal(["Маленька Мавринка біжить через поле.", "Вовк дивиться з-за дерева.", "Сонце сідає за гори."], ui.Parts.Select(TextOf));
        var seen = new List<string>();
        var highlight = ui.Named<Canvas>("Highlight");
        Until(() =>
        {
            if (ui.Get<Part?>("shown") is { } p && !seen.Contains(TextOf(p)) && highlight.Children.Count > 0) seen.Add(TextOf(p));
            return !ui.Playing;
        }, "кінець запису");
        Assert.Equal(ui.Parts.Select(TextOf), seen);
        Pump(100);
        Assert.Empty(highlight.Children);
        Assert.Single(ui.History.Find());  // озвучене зберігається саме
    });

    [WindowFact]
    public void One_sentence_is_spoken_again_and_others_stay() => ui.Run(() =>
    {
        ui.Editor.Text = Story;
        Speak();
        var old = ui.Parts;
        ui.Editor.Select(ui.Editor.Text.IndexOf("Вовк") + 2, 0);
        Pump(100);
        var popup = ui.Named<Popup>("ResayPopup");
        ui.Call("Resay_Click", ui.Window, new RoutedEventArgs());
        Until(() => popup.IsOpen, "вибір манери", 5);
        Click(Button(popup.Child, "Повільніше"));
        ui.Idle();
        double Length(Part p) => p.To - p.From;
        Assert.True(Length(ui.Parts[1]) > Length(old[1]) * 1.05);
        Assert.Equal(Length(old[0]), Length(ui.Parts[0]), 0.01);
        Assert.Equal(Length(old[2]), Length(ui.Parts[2]), 0.01);
        Until(() => !ui.Playing, "зупинку після речення");
        Assert.True(ui.Get<Balakun.Player>("player").Position.TotalSeconds < ui.Parts[2].From + 0.5);
        popup.IsOpen = false;
    });

    [WindowFact]
    public void Dialogue_offers_different_voices() => ui.Run(() =>
    {
        ui.Editor.Text = "Вовк: Хто там?\r\nМишка: Це я!\r\nВовк: Заходь.";
        var roles = ui.Expect<RolesWindow>(_ => { });
        ui.Modal<Ask>(() => Click(ui.Named<Button>("SpeakButton")), d => Click(Button(d, "Вибрати голоси")));
        roles();
        ui.Idle();
        Assert.Equal(["Хто там?", "Це я!", "Заходь."], ui.Parts.Select(TextOf));  // імена не читаються
    });

    [WindowFact]
    public void Book_is_saved_by_chapters() => ui.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory("balakun-book-");
        ui.Editor.Text = "Розділ 1. Ліс\r\nБув собі ліс.\r\nРозділ 2. Поле\r\nА за лісом поле.";
        ui.Modal<ChaptersWindow>(() => ui.Call("Chapters_Click", ui.Window, new RoutedEventArgs()), d => Wait((Task)CallOn(d, "Voice", folder.FullName)!));
        Assert.Equal(["01 Розділ 1. Ліс.mp3", "02 Розділ 2. Поле.mp3"], folder.GetFiles().Select(f => f.Name));
        Assert.All(folder.GetFiles(), f => Assert.True(f.Length > 5000));
        folder.Delete(true);
    });

    [WindowFact]
    public void Music_sample_plays_and_stops() => ui.Run(() =>
    {
        ui.Named<ComboBox>("MusicChoice").SelectedIndex = 1;
        Pump(100);
        var (button, sample) = (ui.Named<Button>("MusicSample"), ui.Get<Balakun.Player>("sample"));
        Click(button);
        Until(() => sample.IsPlaying, "музику", 10);
        Click(button);
        Assert.False(sample.IsPlaying);
    });

    [WindowFact]
    public void Broken_file_is_explained_in_plain_words() => ui.Run(() =>
    {
        var file = Path.GetTempFileName();
        File.WriteAllText(file, "це не музика");
        ui.Modal<Ask>(() => Wait(ui.Window.UseMusic(file)), d => Assert.Contains(All<TextBlock>(d), t => t.Text.Contains("MP3 або WAV")));
        File.Delete(file);
    });

    // --- власний голос -------------------------------------------------------------------------------------

    AddVoiceWindow OpenAddVoice(Func<IWaveIn>? microphone)
    {
        var w = new AddVoiceWindow(ui.Window) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = 0, ShowActivated = false };
        w.MicrophoneCount = () => microphone is null ? 0 : 1;
        if (microphone is not null) w.NewMicrophone = microphone;
        w.Show();
        Pump(150);
        return w;
    }

    [WindowFact]
    public void Microphone_problems_are_explained() => ui.Run(() =>
    {
        void Check(Func<IWaveIn>? microphone, string expected)
        {
            var w = OpenAddVoice(microphone);
            Click(Of<Button>(w, "record"));
            Until(() => Of<TextBlock>(w, "message").Text.Contains(expected), expected, 10);
            Assert.False(Of<Button>(w, "listen").IsEnabled);
            w.Close();
        }
        var silence = new byte[44100 * 2 * 20];
        Check(null, "не знайдено");
        Check(() => new FakeMicrophone(silence, denied: true), "Не вдалося ввімкнути");
        Check(() => new FakeMicrophone(silence, unplugged: true), "перервався");
    });

    [WindowFact]
    public void Voice_is_recorded_created_used_and_deleted() => ui.Run(() =>
    {
        // Замість людини в мікрофон говорить сама програма
        var speech = Path.Combine(Path.GetTempPath(), $"balakun-speech-{Environment.ProcessId}.wav");
        var engine = ui.Get<EngineClient>("engine");
        Wait(engine.Speak(new("Уночі випав сніг, і в нашому місті стало зовсім тихо. А ти чуєш, як він рипить під ногами? Візьми шапку, рукавички і шарф.", ui.Window.AllVoices[4]), speech));
        byte[] pcm;
        using (var reader = new WaveFileReader(speech))
        using (var same = new MediaFoundationResampler(reader, new WaveFormat(44100, 16, 1)))
        {
            var all = new MemoryStream();
            var buffer = new byte[8820];
            for (int n; (n = same.Read(buffer, 0, buffer.Length)) > 0;) all.Write(buffer, 0, n);
            pcm = all.ToArray();
        }
        File.Delete(speech);

        var microphone = new FakeMicrophone(pcm);
        var w = OpenAddVoice(() => microphone);
        Click(Of<Button>(w, "record"));
        Until(() => microphone.Said, "запис", 30);
        Click(Of<Button>(w, "record"));
        Until(() => Of<TextBlock>(w, "status").Text.StartsWith("Записано"), "кінець запису", 5);
        Of<TextBox>(w, "name").Text = "Пробний";
        Assert.False(Of<Button>(w, "create").IsEnabled);  // без згоди не можна
        Click(Of<CheckBox>(w, "consent"), new Point(10, 10));
        Assert.True(Of<Button>(w, "create").IsEnabled);
        Click(Of<Button>(w, "create"));
        Until(() => !w.IsVisible, "новий голос");
        Assert.Equal("Пробний", ui.Get<Voice>("SelectedVoice").Name);

        ui.Editor.Text = "Це мій голос.";
        Speak();
        Assert.Single(ui.Parts);
        ui.Call("StopPlayer");
        Get_rid_of("Пробний");
    });

    void Get_rid_of(string name)
    {
        Click(ui.Named<RadioButton>("VoicesOwn"));
        var delete = All<Button>(ui.Named<ListBox>("VoiceList")).First(b => (b.DataContext as Voice)?.Name == name && b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b).Contains("идалити"));
        ui.Modal<Ask>(() => Click(delete), d => Click(Button(d, "Видалити")));
        Assert.DoesNotContain(ui.Window.AllVoices, v => v.Name == name);
    }
}
