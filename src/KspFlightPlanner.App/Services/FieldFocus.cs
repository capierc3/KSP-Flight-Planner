using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace KspFlightPlanner.App.Services;

/// <summary>
/// Saving when you leave a field rather than while you type in it: <see cref="Typing"/> says a text box has the keyboard,
/// and <see cref="Left"/> fires once one loses it (another field, a click elsewhere, or switching to another window).
/// </summary>
public static class FieldFocus
{
    private static bool _hooked;

    /// <summary>A text box (or an editable dropdown's) has the keyboard now.</summary>
    public static bool Typing => Keyboard.FocusedElement is TextBoxBase;

    /// <summary>A text box lost the keyboard. Raised after its LostFocus bindings have written their value.</summary>
    public static event Action? Left;

    /// <summary>Called once at start-up.</summary>
    public static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        EventManager.RegisterClassHandler(typeof(TextBoxBase), UIElement.LostKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler((s, _) =>
                ((DispatcherObject)s).Dispatcher.BeginInvoke(() => Left?.Invoke(), DispatcherPriority.Background)));
    }
}
