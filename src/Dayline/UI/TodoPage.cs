using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Platform.Storage;

namespace Dayline
{
    // The To-do page: lists of everyday tasks, typed the way you'd say them.
    sealed partial class AppWindow
    {
        public Action<Action<TaskList>> TaskEdit;      // the controller runs the change, saves and redraws

        string todoList = TaskList.Inbox;      // where a task goes when its text names no #list
        string todoDraft = "";
        string renaming;                       // the list whose name is being edited
        string editingKey;                     // the task being retyped
        bool naming;                           // typing a new list's name
        string focusListAdd;                   // after adding inside a list card, keep typing there
        string undoText, undoSnapshot;
        readonly DispatcherTimer undoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        readonly Dictionary<string, DispatcherTimer> finishing = new Dictionary<string, DispatcherTimer>();

        // Runs a change to the tasks and offers to take it back.
        void Change(string done, Action<TaskList> change)
        {
            if (TaskEdit == null) return;
            Keyboard.ClearFocus();
            TaskEdit(t =>
            {
                if (done != null) undoSnapshot = t.Snapshot();
                change(t);
            });
            if (done == null) return;
            undoText = done;
            undoTimer.Stop();
            undoTimer.Tick -= UndoExpired;
            undoTimer.Tick += UndoExpired;
            undoTimer.Start();
            Rebuild();
        }

        void UndoExpired(object sender, EventArgs e)
        {
            undoTimer.Stop();
            undoText = null;
            undoSnapshot = null;
            if (!(IsKeyboardFocusWithin && Keyboard.FocusedElement is TextBox)) Rebuild();
        }

        void Undo()
        {
            string snapshot = undoSnapshot;
            undoTimer.Stop();
            undoText = null;
            undoSnapshot = null;
            if (snapshot != null && TaskEdit != null) TaskEdit(t => t.Restore(snapshot));
            Rebuild();
        }

        static string Quote(string title) { return "“" + (title.Length > 40 ? title.Substring(0, 39) + "…" : title) + "”"; }

        Control TodoPage()
        {
            DateTime now = state.Now;
            StackPanel body;
            StackPanel outer = PageShell("To-do", "Errands, chores and plans. Type a day, a time or a repeat right into the task.", out body);
            AcceptPhotoDrops(outer);
            List<string> lists = state.Lists;
            if (!lists.Contains(todoList)) todoList = TaskList.Inbox;

            // One Add button; the form or the typing box opens under it only when asked for.
            if (taskForm == null || taskFormNew)
            {
                Control addButton = AddButton("Add a task", () => { taskForm = null; todoTyping = true; focusQuickAdd = true; Rebuild(); }, OpenTaskMenu);
                addButton.Margin = new Thickness(0, 0, 0, 16);
                body.Children.Add(addButton);
            }
            if (taskForm != null) body.Children.Add(Section(taskFormNew ? "New task" : "Edit task", Capture(lists, now)));
            else if (todoTyping || naming)
            {
                Border typing = Section("Type a task", Capture(lists, now));
                var head = (Panel)typing.Child;
                Button close = ClosePanel(() => { todoTyping = false; naming = false; Rebuild(); }, "Close the typing box");
                close.HorizontalAlignment = HorizontalAlignment.Right;
                close.VerticalAlignment = VerticalAlignment.Top;
                close.Margin = new Thickness(0, -4, -6, 0);
                var layered = new Grid();
                typing.Child = layered;
                layered.Children.Add(head);
                layered.Children.Add(close);
                body.Children.Add(typing);
            }
            if (undoText != null) body.Children.Add(UndoBar());

            var open = state.Tasks.Concat(state.Shared).Where(t => !t.Done || finishing.ContainsKey(t.Key)).ToList();
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new StackPanel();
            var right = new StackPanel();
            Grid.SetColumn(right, 2);
            grid.Children.Add(left);
            grid.Children.Add(right);
            // Lists with tasks first, so empty ones don't push the full ones down; then deal into two columns.
            var shown = lists.OrderBy(l => open.Any(t => t.List == l) ? 0 : 1).ToList();
            double leftCount = 0, rightCount = 0;
            foreach (string l in shown)
            {
                List<DueItem> items = open.Where(t => t.List == l).ToList();
                double size = 2 + items.Count;
                StackPanel column = leftCount <= rightCount ? left : right;
                if (column == left) leftCount += size; else rightCount += size;
                column.Children.Add(ListCard(l, items, lists, now));
            }
            body.Children.Add(grid);

            var done = state.Tasks.Where(t => t.Done && !finishing.ContainsKey(t.Key)).OrderByDescending(t => t.DoneOn ?? DateTime.MinValue).ToList();
            if (done.Count > 0)
            {
                var panel = new StackPanel();
                foreach (DueItem d in done.Take(10)) panel.Children.Add(TaskRow(d, lists, now, true));
                if (done.Count > 10) panel.Children.Add(Ui.T("+" + (done.Count - 10) + " more", 12, "Text3"));
                body.Children.Add(Section("Done this week", panel, "Untick to bring one back. They clear after 7 days."));
            }
            return outer;
        }

        // ---------------------------------------------------------------- capture

        DueItem taskForm;                      // the task open in the fill-in form, null when it's closed
        bool taskFormNew;

        void OpenTaskForm(DueItem item, bool isNew) { taskForm = item; taskFormNew = isNew; scrollTopNext = true; Rebuild(); }

        Control Capture(List<string> lists, DateTime now)
        {
            if (taskForm != null)
                return Forms.Task(taskForm, lists, taskFormNew, now, saved =>
                {
                    bool isNew = taskFormNew;
                    taskForm = null;
                    if (isNew) todoDraft = "";
                    Change(isNew ? null : "Saved " + Quote(saved.Title), t => t.Put(saved, now));
                    Rebuild();
                }, () => { taskForm = null; Rebuild(); });
            var host = new StackPanel();

            // Which list a plain task lands in.
            var chips = new WrapPanel();
            foreach (string l in lists)
            {
                string name = l;
                int count = state.Tasks.Count(t => !t.Done && t.List == l);
                var chip = new RadioButton { Content = count > 0 ? l + "  " + count : l, GroupName = "list", IsChecked = l == todoList, Classes = { "Segment" }, Margin = new Thickness(0, 0, 2, 2), MinWidth = 76 };
                AutomationProperties.SetName(chip, "Add to " + l);
                chip.Checked += (o, e) => { todoList = name; focusQuickAdd = true; Rebuild(); };
                chips.Children.Add(chip);
            }
            if (naming)
            {
                var field = new TextBox { Classes = { "InlineField" }, FontSize = 13, MinWidth = 130, Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Watermark = "List name" };
                AutomationProperties.SetName(field, "New list name");
                field.Loaded += (o, e) => field.Focus();
                Action finish = () =>
                {
                    if (!naming) return;
                    naming = false;
                    string text = field.Text;
                    if (TaskList.CleanName(text).Length == 0) { Rebuild(); return; }
                    string made = null;
                    Change(null, t => made = t.AddList(text));
                    if (made != null) todoList = made;
                    focusQuickAdd = true;
                    Rebuild();
                };
                field.KeyDown += (o, e) =>
                {
                    if (e.Key == Key.Enter) { e.Handled = true; finish(); }
                    else if (e.Key == Key.Escape) { e.Handled = true; naming = false; Rebuild(); }
                };
                field.LostFocus += (o, e) => finish();
                chips.Children.Add(field);
            }
            else
            {
                Button add = Ui.Btn("+ New list", "RowButton", () => { naming = true; Rebuild(); });
                add.SetResourceReference(TemplatedControl.ForegroundProperty, "Accent");
                add.VerticalAlignment = VerticalAlignment.Center;
                add.Margin = new Thickness(4, 0, 0, 2);
                chips.Children.Add(add);
            }
            var chipBox = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(2, 2, 0, 0), Child = chips, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
            chipBox.SetResourceReference(Border.BackgroundProperty, "Hover");
            host.Children.Add(chipBox);

            // The field, with a placeholder that matches the list.
            var grid = new Grid();
            var box = new TextBox { Classes = { "Field" }, FontSize = 15, Text = todoDraft, Watermark = Example(todoList), Padding = new Thickness(11, 8, 11, 8) };
            box.SetResourceReference(TextBox.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(box, "New task for " + todoList);
            PasteAsList(box, null, now);
            grid.Children.Add(box);
            host.Children.Add(grid);

            var photoRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            Button form = Ui.Btn("Use a form instead", "RowButton", () =>
            {
                DueItem start = todoDraft.Trim().Length > 0 ? Dayline.QuickAdd.Parse(todoDraft, now) : new DueItem();
                if (start.Course.Length == 0 && todoList != TaskList.Inbox) start.Course = todoList;
                start.Key = "";
                todoTyping = false;
                OpenTaskForm(start, true);
            });
            Button others = Ui.Btn("More options", "RowButton", null);
            others.Click += (o, e) => OpenTaskMenu(others);
            form.Margin = new Thickness(-10, 0, 8, 0);
            photoRow.Children.Add(form);
            others.Margin = new Thickness(0, 0, 8, 0);
            photoRow.Children.Add(others);
            foreach (Button link in new[] { form, others }) link.SetResourceReference(TemplatedControl.ForegroundProperty, "Accent");
            Button photo = Ui.Btn(readingPhoto ? "Reading…" : "Add from a photo", "RowButton", () => PickPhoto(null));
            photo.IsEnabled = !readingPhoto;
            photo.Margin = new Thickness(0, 0, 8, 0);
            ToolTip.SetTip(photo, "Pick a photo or screenshot of a list. You can also paste one here or drop it on this page.");
            photoRow.Children.Add(photo);
            if (photoNote != null)
            {
                TextBlock note = Ui.T(photoNote, 13, readingPhoto ? "Text3" : "Warn");
                note.VerticalAlignment = VerticalAlignment.Center;
                photoRow.Children.Add(note);
            }
            host.Children.Add(photoRow);

            // What the text will become, as pills; and #list suggestions while typing a tag.
            var pills = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), MinHeight = 26 };
            host.Children.Add(pills);
            var suggest = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            host.Children.Add(suggest);

            Func<string> tagPrefix = () =>
            {
                int caret = box.CaretIndex;
                string before = box.Text.Substring(0, Math.Min(caret, box.Text.Length));
                int hash = before.LastIndexOf('#');
                if (hash < 0 || before.Substring(hash).Contains(" ")) return null;
                return before.Substring(hash + 1);
            };
            Action<string> complete = name =>
            {
                int caret = box.CaretIndex;
                string before = box.Text.Substring(0, caret);
                int hash = before.LastIndexOf('#');
                string tag = "#" + name.Replace(' ', '-') + " ";
                string after = box.Text.Substring(caret).TrimStart();
                box.Text = box.Text.Substring(0, hash) + tag + after;
                box.CaretIndex = hash + tag.Length;
                box.Focus();
            };
            Func<List<string>> matches = () =>
            {
                string prefix = tagPrefix();
                if (prefix == null) return new List<string>();
                return lists.Where(l => l != TaskList.Inbox && l.Replace(' ', '-').StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase)).Take(6).ToList();
            };
            Action refresh = () =>
            {
                todoDraft = box.Text;
                pills.Children.Clear();
                suggest.Children.Clear();
                if (todoDraft.Trim().Length == 0)
                {
                    pills.Children.Add(Ui.T("Try “Date night Fri 7pm”, “Trash every Tue #home” or “g milk” (a first letter picks the list).", 12.5, "Text3"));
                    return;
                }
                DueItem guess = Dayline.QuickAdd.Parse(todoDraft, now);
                string list = guess.Course.Length > 0 ? (lists.FirstOrDefault(l => string.Equals(l, guess.Course, StringComparison.CurrentCultureIgnoreCase)) ?? guess.Course) : todoList;
                bool newList = !lists.Any(l => string.Equals(l, list, StringComparison.CurrentCultureIgnoreCase));
                pills.Children.Add(Pill(newList ? "New list: " + list : list, "Accent"));
                if (guess.Due.HasValue) pills.Children.Add(Pill(DueList.When(guess, now), "Text2"));
                if (guess.Repeat.Length > 0) pills.Children.Add(Pill("repeats " + guess.Repeat, "Text2"));
                TextBlock enter = Ui.T("Enter to add", 12, "Text3");
                enter.VerticalAlignment = VerticalAlignment.Center;
                enter.Margin = new Thickness(6, 0, 0, 4);
                pills.Children.Add(enter);

                List<string> m = matches();
                if (m.Count > 0)
                {
                    TextBlock lead = Ui.T("Lists:", 12, "Text3");
                    lead.VerticalAlignment = VerticalAlignment.Center;
                    lead.Margin = new Thickness(0, 0, 6, 0);
                    suggest.Children.Add(lead);
                    foreach (string l in m)
                    {
                        string name = l;
                        Button b = Ui.Btn("#" + l, "SecondaryButton", () => complete(name));
                        b.Margin = new Thickness(0, 0, 6, 0);
                        b.Focusable = false;
                        suggest.Children.Add(b);
                    }
                    TextBlock tab = Ui.T("Tab picks the first", 12, "Text3");
                    tab.VerticalAlignment = VerticalAlignment.Center;
                    suggest.Children.Add(tab);
                }
            };
            box.TextChanged += (o, e) => refresh();
            box.PropertyChanged += (o, e) => { if (e.Property == TextBox.CaretIndexProperty && box.IsFocused) refresh(); };
            box.KeyDown += (o, e) =>
            {
                if (e.Key == Key.Tab)
                {
                    List<string> m = matches();
                    if (m.Count > 0) { e.Handled = true; complete(m[0]); }
                    return;
                }
                if (e.Key == Key.Escape) { box.Text = ""; e.Handled = true; return; }
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                string text = todoDraft.Trim();
                if (text.Length == 0) return;
                todoDraft = "";
                focusQuickAdd = true;
                DueItem added = null;
                string into = todoList;
                Change("", t => added = t.Add(text, now, into));
                if (added != null) undoText = "Added " + Quote(added.Title) + " to " + added.List + (added.Due.HasValue ? ", " + DueList.When(added, now) : "");
                Rebuild();
            };
            if (focusQuickAdd)
            {
                focusQuickAdd = false;
                box.Loaded += (o, e) => { box.Focus(); box.CaretIndex = box.Text.Length; };
            }
            refresh();
            return host;
        }

        static string Example(string list)
        {
            switch (list)
            {
                case "Home": return "Fix the closet door";
                case "Errands": return "Grocery shopping Sat morning";
                case "Personal": return "Date night Fri 7pm";
                case TaskList.Inbox: return "Call mom tomorrow";
                case "Groceries": return "Milk, eggs, coffee";
                case TaskList.Someday: return "Learn guitar";
            }
            return "Add to " + list;
        }

        static Border Pill(string text, string brush)
        {
            TextBlock t = Ui.T(text, 12, brush, FontWeight.Medium);
            var pill = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(0, 0, 6, 4), Child = t, BorderThickness = new Thickness(1) };
            pill.SetResourceReference(Border.BorderBrushProperty, "Line");
            pill.SetResourceReference(Border.BackgroundProperty, "Surface");
            return pill;
        }

        Control UndoBar()
        {
            var bar = new DockPanel { Margin = new Thickness(0, -8, 0, 16) };
            Button undo = Ui.Btn("Undo", "SecondaryButton", Undo);
            DockPanel.SetDock(undo, Dock.Right);
            bar.Children.Add(undo);
            TextBlock text = Ui.T(undoText, 13, "Text2");
            text.VerticalAlignment = VerticalAlignment.Center;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            bar.Children.Add(text);
            var box = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 6, 6, 6), Child = bar, BorderThickness = new Thickness(1) };
            box.SetResourceReference(Border.BackgroundProperty, "Highlight");
            box.SetResourceReference(Border.BorderBrushProperty, "Line");
            return new Border { Child = box, Margin = new Thickness(0, -6, 0, 18) };
        }

        // ---------------------------------------------------------------- lists

        Control ListCard(string list, List<DueItem> items, List<string> lists, DateTime now)
        {
            var panel = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            bool inbox = list == TaskList.Inbox;
            if (!inbox)
            {
                Button more = Ui.Btn("", "IconButton", null);
                ToolTip.SetTip(more, "List options");
                AutomationProperties.SetName(more, list + " options");
                var menu = NewMenu();
                menu.Items.Add(MenuRow("Rename list", () => { renaming = list; Rebuild(); }));
                bool aisles = Aisles.On(state.Book, list);
                menu.Items.Add(MenuRow(aisles ? "Stop sorting by store aisle" : "Sort by store aisle", () => Change(null, t => t.Set("aisles:" + list, aisles ? "0" : "1"))));
                menu.Items.Add(MenuRow("Delete list (tasks move to To-do)", () => Change("Deleted the " + list + " list", t => t.DeleteList(list))));
                more.Click += (o, e) => { menu.PlacementTarget = more; menu.Placement = PlacementMode.Bottom; menu.Open(more); };
                DockPanel.SetDock(more, Dock.Right);
                head.Children.Add(more);
            }
            if (renaming == list)
            {
                var field = new TextBox { Classes = { "InlineField" }, Text = list, FontSize = 16, FontWeight = FontWeight.Medium };
                field.SetResourceReference(TextBox.FontFamilyProperty, "DisplayFont");
                AutomationProperties.SetName(field, "Rename " + list);
                field.Loaded += (o, e) => { field.Focus(); field.SelectAll(); };
                Action finish = () =>
                {
                    if (renaming != list) return;
                    renaming = null;
                    string to = field.Text;
                    if (TaskList.CleanName(to).Length > 0 && TaskList.CleanName(to) != list)
                    {
                        bool ok = false;
                        Change(null, t => ok = t.RenameList(list, to));
                        if (ok && todoList == list) todoList = TaskList.CleanName(to);
                    }
                    Rebuild();
                };
                field.KeyDown += (o, e) =>
                {
                    if (e.Key == Key.Enter) { e.Handled = true; finish(); }
                    else if (e.Key == Key.Escape) { e.Handled = true; renaming = null; Rebuild(); }
                };
                field.LostFocus += (o, e) => finish();
                head.Children.Add(field);
            }
            else
            {
                var title = new StackPanel { Orientation = Orientation.Horizontal };
                TextBlock name = Ui.T(list, 16, "Text", FontWeight.Medium);
                name.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
                title.Children.Add(name);
                int late = items.Count(i => i.IsOverdue(now));
                TextBlock count = Ui.T(items.Count == 0 ? "" : "  " + items.Count + (late > 0 ? ", " + late + " late" : ""), 12.5, late > 0 ? "Warn" : "Text3");
                count.VerticalAlignment = VerticalAlignment.Center;
                title.Children.Add(count);
                if (!inbox)
                {
                    title.Cursor = Cursors.Hand;
                    ToolTip.SetTip(title, "Double-click to rename");
                    title.PointerPressed += (o, e) => { if (e.ClickCount == 2) { renaming = list; Rebuild(); } };
                }
                head.Children.Add(title);
            }
            panel.Children.Add(head);

            if (Aisles.On(state.Book, list) && items.Count > 0)
            {
                foreach (var aisle in items.GroupBy(i => Aisles.For(i.Title)).OrderBy(g => Array.IndexOf(Aisles.Order, g.Key)))
                {
                    TextBlock h = Ui.T(aisle.Key, 12, "Text3", FontWeight.Medium);
                    h.Margin = new Thickness(0, 8, 0, 2);
                    panel.Children.Add(h);
                    foreach (DueItem d in aisle.OrderBy(t => t.Title, StringComparer.CurrentCulture)) panel.Children.Add(TaskRow(d, lists, now, false));
                }
            }
            else
            foreach (DueItem d in items.OrderBy(t => t.Due.HasValue ? 0 : 1).ThenBy(t => t.Due ?? DateTime.MaxValue).ThenBy(t => t.Title, StringComparer.CurrentCulture))
                panel.Children.Add(TaskRow(d, lists, now, false));
            if (items.Count == 0) panel.Children.Add(Ui.T(inbox ? "Nothing here. Tasks with no list land here." : "Nothing on this list.", 12.5, "Text3"));

            panel.Children.Add(InlineAdd(list, now));

            var box = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(ThemeKit.Current.Radius), Padding = new Thickness(18, 14, 14, 12), Margin = new Thickness(0, 0, 0, 16), Child = panel };
            box.SetResourceReference(Border.BackgroundProperty, "Surface");
            box.SetResourceReference(Border.BorderBrushProperty, "Line");
            return box;
        }

        // A quiet field at the bottom of each list, for adding straight into it.
        static string Ago(DateTime when, DateTime now)
        {
            int days = (int)(now.Date - when.Date).TotalDays;
            return days <= 0 ? "today" : days == 1 ? "1 day ago" : days + " days ago";
        }

        // Pasting several lines adds each as its own task (into the list given, or the picked one).
        // A pasted photo or screenshot is read for its text instead.
        void PasteAsList(TextBox field, string list, DateTime now)
        {
            field.PastingFromClipboard += async (o, e) =>
            {
                var clip = TopLevel.GetTopLevel(field)?.Clipboard;
                if (clip == null) return;
                e.Handled = true;       // paste by hand below, so a list or a picture can be handled first
                try { await PasteInto(field, clip, list, now); }
                catch (Exception ex) { Program.Trace("paste: " + ex.Message); }
            };
        }

        async System.Threading.Tasks.Task PasteInto(TextBox field, Avalonia.Input.Platform.IClipboard clip, string list, DateTime now)
        {
            {
                string text = await clip.GetTextAsync();
                if (string.IsNullOrEmpty(text))
                {
                    string[] formats = await clip.GetFormatsAsync() ?? new string[0];
                    if (formats.Contains(DataFormats.Files))
                    {
                        var items = await clip.GetDataAsync(DataFormats.Files) as IEnumerable<Avalonia.Platform.Storage.IStorageItem>;
                        List<string> files = (items ?? new Avalonia.Platform.Storage.IStorageItem[0]).Select(i => i.TryGetLocalPath()).Where(PhotoText.IsPhoto).ToList();
                        if (files.Count > 0) { AddFromPhotos(files, null, list); return; }
                    }
                    foreach (string f in new[] { "PNG", "public.png", "image/png" })
                    {
                        if (!formats.Contains(f)) continue;
                        var bytes = await clip.GetDataAsync(f) as byte[];
                        if (bytes == null) continue;
                        using (var ms = new System.IO.MemoryStream(bytes)) AddFromPhotos(null, new Avalonia.Media.Imaging.Bitmap(ms), list);
                        return;
                    }
                    return;
                }
                List<string> lines = Aisles.Lines(text);
                if (lines.Count < 2) { InsertText(field, text); return; }
                string into = list ?? todoList;
                Change("", t => { foreach (string l in lines) t.Add(l, now, into); });
                undoText = "Added " + lines.Count + " items to " + into;
                if (list != null) focusListAdd = list; else { todoDraft = ""; focusQuickAdd = true; }
                Program.Trace("pasted " + lines.Count + " into " + into);
                Rebuild();
            }
        }

        static void InsertText(TextBox field, string text)
        {
            string current = field.Text ?? "";
            int start = Math.Min(field.SelectionStart, field.SelectionEnd), end = Math.Max(field.SelectionStart, field.SelectionEnd);
            start = Math.Max(0, Math.Min(start, current.Length)); end = Math.Max(start, Math.Min(end, current.Length));
            field.Text = current.Substring(0, start) + text + current.Substring(end);
            field.CaretIndex = start + text.Length;
        }

        string photoNote;
        bool readingPhoto;

        static List<string> PhotoFiles(IDataObject data)
        {
            if (data == null || !data.Contains(DataFormats.Files)) return new List<string>();
            var files = data.GetFiles();
            return (files ?? new Avalonia.Platform.Storage.IStorageItem[0]).Select(f => f.TryGetLocalPath()).Where(PhotoText.IsPhoto).ToList();
        }

        // Photos (files) or a pasted image become tasks, one per line of text found.
        async void AddFromPhotos(List<string> files, Avalonia.Media.Imaging.Bitmap image, string list)
        {
            if (readingPhoto) return;
            string into = list ?? todoList;
            readingPhoto = true;
            photoNote = "Reading the photo…";
            Rebuild();
            var lines = new List<string>();
            try
            {
                if (image != null) lines.AddRange(await PhotoText.ReadImage(image));
                foreach (string f in files ?? new List<string>()) lines.AddRange(await PhotoText.ReadFile(f));
                List<string> items = PhotoText.Items(lines);
                Program.Trace("photo: " + lines.Count + " lines, " + items.Count + " items into " + into);
                photoNote = items.Count == 0 ? "Didn't find any text in that photo. A closer, well-lit shot reads best." : null;
                readingPhoto = false;
                if (items.Count > 0)
                {
                    DateTime now = state.Now;
                    Change("Added " + items.Count + (items.Count == 1 ? " item" : " items") + " to " + into + " from the photo", t => { foreach (string l in items) t.Add(l, now, into); });
                    return;
                }
            }
            catch (Exception ex)
            {
                Program.Trace("photo failed: " + ex.Message);
                photoNote = ex is InvalidOperationException ? ex.Message : "Couldn't read that photo. Try a PNG or JPG.";
            }
            readingPhoto = false;
            Rebuild();
        }

        async void PickPhoto(string list)
        {
            var storage = StorageProvider;
            Avalonia.Platform.Storage.IStorageFolder start = null;
            try { start = await storage.TryGetWellKnownFolderAsync(Avalonia.Platform.Storage.WellKnownFolder.Pictures); } catch (Exception) { }
            var picked = await storage.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Choose a photo or screenshot of a list",
                AllowMultiple = true,
                SuggestedStartLocation = start,
                FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Photos and screenshots") { Patterns = PhotoText.Kinds.Select(k => "*" + k).ToList() } }
            });
            List<string> files = picked.Select(f => f.TryGetLocalPath()).Where(p => p != null).ToList();
            if (files.Count > 0) AddFromPhotos(files, null, list);
        }

        // Drop photos anywhere on the To-do page.
        void AcceptPhotoDrops(Control page)
        {
            DragDrop.SetAllowDrop(page, true);
            page.AddHandler(DragDrop.DragOverEvent, (o, e) =>
            {
                if (PhotoFiles(e.Data).Count == 0) return;
                e.DragEffects = DragDropEffects.Copy;
                e.Handled = true;
            });
            page.AddHandler(DragDrop.DropEvent, (o, e) =>
            {
                List<string> files = PhotoFiles(e.Data);
                if (files.Count == 0) return;
                e.Handled = true;
                AddFromPhotos(files, null, null);
            });
        }

        Control InlineAdd(string list, DateTime now)
        {
            var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            TextBlock plus = Ui.T("+", 15, "Text3");
            plus.Margin = new Thickness(5, 3, 0, 0);
            plus.IsHitTestVisible = false;
            var field = new TextBox { Classes = { "InlineField" }, FontSize = 13.5, Padding = new Thickness(26, 0, 0, 0) };
            AutomationProperties.SetName(field, "Add to " + list);
            PasteAsList(field, list, now);
            TextBlock hint = Ui.T(Aisles.On(state.Book, list) ? "Add items, or paste a whole list" : "Add to " + list, 13.5, "Text3");
            hint.Margin = new Thickness(28, 4, 0, 0);
            hint.IsHitTestVisible = false;
            field.TextChanged += (o, e) => hint.IsVisible = field.Text.Length == 0;
            field.KeyDown += (o, e) =>
            {
                if (e.Key == Key.Escape) { field.Text = ""; Keyboard.ClearFocus(); e.Handled = true; return; }
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                string text = field.Text.Trim();
                if (text.Length == 0) return;
                focusListAdd = list;
                DueItem added = null;
                Change("", t => added = t.Add(text, now, list));
                if (added != null) undoText = "Added " + Quote(added.Title) + " to " + added.List + (added.Due.HasValue ? ", " + DueList.When(added, now) : "");
                Rebuild();
            };
            if (focusListAdd == list)
            {
                focusListAdd = null;
                field.Loaded += (o, e) => field.Focus();
            }
            grid.Children.Add(field);
            grid.Children.Add(plus);
            grid.Children.Add(hint);
            return grid;
        }

        // ---------------------------------------------------------------- tasks

        Control TaskRow(DueItem item, List<string> lists, DateTime now, bool doneList)
        {
            if (editingKey == item.Key) return EditRow(item, now);

            bool leaving = finishing.ContainsKey(item.Key);
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2), Background = Brushes.Transparent };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var check = new CheckBox { IsChecked = item.Done || leaving, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
            AutomationProperties.SetName(check, (item.Done ? "Not done: " : "Done: ") + item.Title);
            check.Click += (o, e) => Tick(item, check.IsChecked == true, doneList);
            row.Children.Add(check);

            var text = new StackPanel { Margin = new Thickness(2, 0, 0, 0), Background = Brushes.Transparent, Cursor = Cursors.IBeam };
            ToolTip.SetTip(text, "Click to edit");
            TextBlock title = Ui.Wrapped(Ui.T(item.Title, 14, item.Done || leaving ? "Text3" : "Text"));
            if (item.Done || leaving) title.TextDecorations = TextDecorations.Strikethrough;
            text.Children.Add(title);
            var parts = new List<string>();
            if (doneList && item.List != TaskList.Inbox) parts.Add(item.List);
            string when = DueList.When(item, now);
            if (when.Length > 0 && !item.Done) parts.Add(when);
            if (item.Repeat.Length > 0) parts.Add(Spaced.Text(item));
            if (item.Repeat.StartsWith("after:", StringComparison.Ordinal) && !item.Done)
            {
                DateTime? last = state.Book.LastDone(item.Key);
                if (last.HasValue) parts.Add("last done " + Ago(last.Value, now));
            }
            if (item.List == TaskList.Waiting && item.Added.HasValue && !item.Done) parts.Add("waiting " + Ago(item.Added.Value, now).Replace(" ago", ""));
            if (item.Nag && !item.Done) parts.Add("nags until done");
            string extra = DueList.Extras(item, now);
            if (extra.Length > 0 && !item.Done) parts.Add(extra);
            if (state.Extras.Highlight != null && state.Extras.Highlight.Key == item.Key && !item.Done) parts.Insert(0, "Today's highlight");
            if (parts.Count > 0)
                text.Children.Add(Ui.T(string.Join(", ", parts), 12, item.IsOverdue(now) ? "Warn" : item.Due.HasValue && item.Due.Value.Date == now.Date && !item.Done ? "Accent" : "Text3"));
            if (item.Details.Length > 0 && !item.Done) text.Children.Add(Ui.Wrapped(Ui.T(item.Details, 12.5, "Text2"), 2, 17));
            string link = state.Book.Get("link:" + item.Key);
            if (link.Length > 0 && !item.Done)
            {
                Uri page;
                string host = Uri.TryCreate(link, UriKind.Absolute, out page) ? page.Host.Replace("www.", "") : "the page";
                Button open = Ui.Btn("Open " + host, "RowButton", () => { if (LinkOpened != null) LinkOpened(link); });
                open.FontSize = 12;
                open.HorizontalAlignment = HorizontalAlignment.Left;
                open.Margin = new Thickness(-10, 0, 0, 0);
                open.Cursor = Cursors.Hand;
                text.Children.Add(open);
            }
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            if (item.Source == "Shared")
            {
                // Someone else's item on a shared list: tick it here; they change it in their own Dayline.
                string from = item.Status.StartsWith("from:", StringComparison.Ordinal) ? item.Status.Substring(5) : "the group";
                text.Children.Add(Ui.T("Added by " + from, 12, "Text3"));
                text.Cursor = Cursors.Arrow;
                ToolTip.SetTip(text, null);
                return row;
            }
            text.PointerReleased += (o, e) => { if (!item.Done) { editingKey = item.Key; Rebuild(); } };

            Button more = Ui.Btn("", "IconButton", null);
            ToolTip.SetTip(more, "More");
            more.VerticalAlignment = VerticalAlignment.Top;
            AutomationProperties.SetName(more, "Options for " + item.Title);
            more.Click += (o, e) =>
            {
                ContextMenu menu = TaskMenu(item, lists, now);
                menu.PlacementTarget = more;
                menu.Placement = PlacementMode.Bottom;
                menu.Open(more);
            };
            row.ContextRequested += (o, e) => { e.Handled = true; ContextMenu m = TaskMenu(item, lists, now); m.Placement = PlacementMode.Pointer; m.Open(row); };
            Grid.SetColumn(more, 2);
            row.Children.Add(more);
            return row;
        }

        // Ticking waits a moment before the task leaves, so a slip can be unticked.
        void Tick(DueItem item, bool done, bool fromDoneList)
        {
            DispatcherTimer pending;
            if (finishing.TryGetValue(item.Key, out pending))
            {
                pending.Stop();
                finishing.Remove(item.Key);
                if (!done) { Rebuild(); return; }
            }
            if (!done || fromDoneList || item.Repeat.Length > 0)
            {
                Change(done && item.Repeat.Length > 0 ? (Spaced.Is(item) ? (Spaced.Step(item) + 1 < Spaced.Days.Length ? "Next review of " + Quote(item.Title) + " in " + (Spaced.Days[Spaced.Step(item) + 1] - Spaced.Days[Spaced.Step(item)]) + " days" : "Finished reviewing " + Quote(item.Title)) : "Next " + Quote(item.Title) + " moved ahead") : null, t => t.SetDone(item, done, state.Now));
                return;
            }
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.4) };
            timer.Tick += (o, e) =>
            {
                timer.Stop();
                if (!finishing.Remove(item.Key)) return;
                Change("Done: " + Quote(item.Title), t => t.SetDone(item, true, state.Now));
            };
            finishing[item.Key] = timer;
            timer.Start();
            Rebuild();
        }

        Control EditRow(DueItem item, DateTime now)
        {
            var field = new TextBox { Classes = { "Field" }, FontSize = 14, Text = Dayline.QuickAdd.Describe(item, now), Padding = new Thickness(2, 3, 2, 3), Margin = new Thickness(0, 2, 0, 2) };
            field.SetResourceReference(TextBox.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(field, "Edit " + item.Title);
            var host = new StackPanel();
            host.Children.Add(field);
            host.Children.Add(Ui.T("Enter saves, Esc cancels. Change the day, time, repeat or #list in the text.", 11.5, "Text3"));
            field.Loaded += (o, e) => { field.Focus(); field.CaretIndex = field.Text.Length; };
            bool closed = false;
            Action save = () =>
            {
                if (closed) return;
                closed = true;
                editingKey = null;
                string text = field.Text.Trim();
                if (text.Length > 0 && text != Dayline.QuickAdd.Describe(item, now)) Change("Edited " + Quote(item.Title), t => t.Edit(item, text, now));
                else Rebuild();
            };
            field.KeyDown += (o, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; save(); }
                else if (e.Key == Key.Escape) { e.Handled = true; closed = true; editingKey = null; Rebuild(); }
            };
            field.LostFocus += (o, e) => Dispatcher.UIThread.Post((save));
            return host;
        }

        ContextMenu TaskMenu(DueItem item, List<string> lists, DateTime now)
        {
            var menu = NewMenu();
            menu.Items.Add(MenuRow("Edit details", () => OpenTaskForm(item, false)));
            menu.Items.Add(MenuRow("Retype", () => { editingKey = item.Key; Rebuild(); }));
            bool isHighlight = state.Extras.Highlight != null && state.Extras.Highlight.Key == item.Key;
            if (!item.Done)
                menu.Items.Add(isHighlight
                    ? MenuRow("Clear today's highlight", () => Change(null, t => t.SetHighlight(null, now)))
                    : MenuRow("Make it today's highlight", () => Change(Quote(item.Title) + " is today's highlight", t => t.SetHighlight(item, now))));
            menu.Items.Add(new Separator { Classes = { "MenuLine" } });
            DateTime sat = now.Date.AddDays(((int)DayOfWeek.Saturday - (int)now.DayOfWeek + 7) % 7);
            if (sat == now.Date && now.DayOfWeek != DayOfWeek.Saturday) sat = sat.AddDays(7);
            DateTime mon = now.Date.AddDays(((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7);
            if (mon <= now.Date) mon = mon.AddDays(7);
            foreach (var choice in new[] { Tuple.Create("Do today", (DateTime?)now.Date), Tuple.Create("Do tomorrow", (DateTime?)now.Date.AddDays(1)),
                                           Tuple.Create(now.DayOfWeek == DayOfWeek.Saturday || now.DayOfWeek == DayOfWeek.Sunday ? "Next weekend" : "This weekend", (DateTime?)(now.DayOfWeek == DayOfWeek.Saturday ? now.Date.AddDays(7) : sat)),
                                           Tuple.Create("Next week", (DateTime?)mon) })
            {
                DateTime? day = choice.Item2;
                menu.Items.Add(MenuRow(choice.Item1, () => Change("Moved " + Quote(item.Title) + " to " + day.Value.ToString("ddd, MMM d"), t => t.SetDue(item, day))));
            }
            if (item.Due.HasValue) menu.Items.Add(MenuRow("Remove date", () => Change("Cleared the date on " + Quote(item.Title), t => t.SetDue(item, null))));
            menu.Items.Add(new Separator { Classes = { "MenuLine" } });
            foreach (string l in lists.Where(l => l != item.List))
            {
                string to = l;
                menu.Items.Add(MenuRow("Move to " + l, () => Change("Moved " + Quote(item.Title) + " to " + to, t => t.MoveTo(item, to == TaskList.Inbox ? "" : to))));
            }
            menu.Items.Add(new Separator { Classes = { "MenuLine" } });
            menu.Items.Add(MenuRow("Delete", () => Change("Deleted " + Quote(item.Title), t => t.Remove(item)), "Warn"));
            return menu;
        }

        static ContextMenu NewMenu()
        {
            return new ContextMenu { Classes = { "Menu" } };
        }

        static MenuItem MenuRow(string text, Action click, string brush = "Text")
        {
            var item = new MenuItem { Header = Ui.T(text, 13, brush), Classes = { "MenuRow" } };
            item.Click += (o, e) => click();
            return item;
        }
    }
}
