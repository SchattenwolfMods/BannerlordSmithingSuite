using SmithingSuite.Logic;
using TaleWorlds.InputSystem;

namespace SmithingSuite.Integration
{
    /// <summary>The real keyboard for <see cref="ConfirmKey"/> (Slice 18, D8): Enter or the numpad Enter. A gamepad stays vanilla.</summary>
    public sealed class EngineConfirmKey : IConfirmKey
    {
        public bool IsDown => Input.IsKeyDown(InputKey.Enter) || Input.IsKeyDown(InputKey.NumpadEnter);
    }
}
