namespace VNLibrary.Core.Input;

/// <summary>v1.48 a key press, as far as text entry cares.</summary>
public enum TextKey { Char, Space, Backspace, Delete, Home, End, Left, Right, Up, Down, Enter, Escape, Tab, Function, Other }

/// <summary>
/// v1.48 which keys an editable text field keeps for itself. TV Mode's single-key shortcuts (I = Details, Space = A, Backspace = B,
/// Delete on a Play Next row, arrows = D-pad) ran before the field saw the key, so typing "Silent Hill" in Game Shelf's catalog
/// search lost every i and I. A focused, editable field now gets letters, digits, punctuation, Space, Backspace, Delete, Home, End,
/// and Left / Right while the caret can still move that way, plus the usual Ctrl editing keys (select all, copy, paste, cut, undo,
/// redo, word moves). AltGr (Ctrl+Alt) letters are text too. Up, Down, Enter, Esc, Tab and F-keys stay with the page, so each field's
/// own rules (Enter searches, Down goes to the results, Esc leaves) keep working, and so do the shortcuts outside a field.
/// </summary>
public static class TextEntryRules
{
    public static bool FieldOwns(TextKey key, bool ctrl, bool alt, bool shift, bool caretAtStart, bool caretAtEnd, bool hasSelection, char? ctrlLetter = null)
    {
        if (ctrl && alt) return key is TextKey.Char; // AltGr: a character on many keyboard layouts
        if (alt) return false;                        // Alt+key: menus and system keys
        if (ctrl)
        {
            if (key == TextKey.Char) return ctrlLetter is 'A' or 'C' or 'V' or 'X' or 'Z' or 'Y';
            return key is TextKey.Left or TextKey.Right or TextKey.Backspace or TextKey.Delete or TextKey.Home or TextKey.End;
        }
        return key switch
        {
            TextKey.Char or TextKey.Space or TextKey.Backspace or TextKey.Delete or TextKey.Home or TextKey.End => true,
            TextKey.Left => !caretAtStart || hasSelection || shift,
            TextKey.Right => !caretAtEnd || hasSelection || shift,
            _ => false,
        };
    }
}
