using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DiscShelf;

public partial class MainWindow
{
    (TextBox label, CheckBox pin) VersionOptions(Panel panel, ImageSettings initial)
    {
        Say("Version label (optional)", "Muted", 12, true, panel);
        var label = new TextBox { Text=initial.VersionLabel, MaxLength=ImageSettings.MaxLabel,
            FontSize=14, Padding=new Thickness(7), Margin=new Thickness(0,-3,0,4) };
        AutomationProperties.SetName(label, "Version label");
        panel.Children.Add(label);
        Say("For display only. Leave blank to use the detected version.", "Muted", 12, inPanel:panel);
        var pin = Option("Pin this version", initial.Pinned, panel);
        Say("Keep this copy out of updates. You can still add another version.", "Muted", 13, inPanel:panel);
        return (label, pin);
    }

    void EditImage(Row row)
    {
        if (Working || library == null || row.File.Trashed) return;
        var file = row.File;
        ShowDialog("Edit image", 565);
        Say(file.Name, "Ink", 14, true);
        ImportMatch? match = null;
        if (ImportMatch.Supported(file.Name))
        {
            match = new ImportMatch(file);
            Body.Children.Add(match);
        }
        else Say(row.Title + "   ·   " + row.Detail, "Muted", 13);

        var (label, pin) = VersionOptions(Body, file.Settings);
        Field("Location", file.FullName, More("File location"));
        CancelButton();
        var save = ActionButton("Save changes", () =>
        {
            if (match?.Ready == false) return;
            _ = SaveImage(row, new ImageSettings(match?.Choice, pin.IsChecked == true, label.Text.Trim()));
        }, "Primary", false);
        if (match != null) match.Changed += () => save.IsEnabled = match.Ready;
    }

    async Task SaveImage(Row row, ImageSettings settings)
    {
        if (Working || library == null || inventory == null || !items.Contains(row) || row.File.Trashed) return;
        var lib = library;
        Dismiss();
        var file = row.File;
        if (file.Settings == settings) return;
        scanning = true;
        Controls();
        try
        {
            var changed = await Task.Run(() =>
            {
                lib.SaveSettings(file, settings);
                lib.Guard(file.DirectoryName);
                file.Check();
                return DiskFile.Read(file.FullName, file.Folder);
            });
            inventory.Images[inventory.Images.IndexOf(file)] = changed;
            items[items.IndexOf(row)] = row.Edited(changed);
            Refresh();
            Note("Image settings saved    ·    " + file.Name);
        }
        catch (Exception e)
        {
            Alert("Couldn’t save image settings", e.Message);
        }
        finally { scanning = false; Controls(); }
        if (items.Any(i => i.State == Mode.Pending)) CheckPending();
    }

    void TogglePin(Row row) => _ = SaveImage(row, row.File.Settings with { Pinned = !row.Pinned });

    ComboBox VersionFolder(Row row)
    {
        Say("The existing image will stay on the drive.", "GoodInk", 13);
        var folders = (inventory?.Folders ?? [row.File.DirectoryName]).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return ExplorePicker("Destination folder", folders, Array.IndexOf(folders, row.File.DirectoryName));
    }

    string? VersionConflict(ComboBox picker, Release release)
    {
        try
        {
            if (library == null || picker.SelectedItem is not string folder) return "Choose a destination folder.";
            library.Destination(folder, release.TargetName, null);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message + " Choose another folder.";
        }
    }
}
