using SmithingSuite.Logic;
using TaleWorlds.InputSystem;

namespace SmithingSuite.Integration
{
    /// <summary>The real keyboard for <see cref="ModifierKeys"/> (Slice 16, D5): either Shift or either Ctrl key.</summary>
    public sealed class EngineModifierKeys : IModifierKeys
    {
        public bool IsShiftDown => Input.IsKeyDown(InputKey.LeftShift) || Input.IsKeyDown(InputKey.RightShift);

        public bool IsCtrlDown => Input.IsKeyDown(InputKey.LeftControl) || Input.IsKeyDown(InputKey.RightControl);
    }
}
