using Avalonia.Input;
using Pixeller.AppServices.EditorUI.LayerPanel;
using Pixeller.ViewModels;
using System;
using System.Threading.Tasks;

namespace Pixeller.AppServices.EditorUI;

public class HotkeysService(
    LayerCmdList commands, 
    EditorVM? viewModel, 
    Action onCancel, 
    Action onConfirm, 
    Func<bool> cancelActiveStroke, 
    Action<int> moveListSelection)
{
    public async Task<(bool Handled, bool NeedsFocus)> Handle(KeyModifiers modifiers, Key key)
    {
        var layerManager = viewModel?.LayerManager;

        switch (modifiers, key)
        {
            case (KeyModifiers.None, Key.Up):
                moveListSelection(-1);
                return (true, false);

            case (KeyModifiers.None, Key.Down):
                moveListSelection(1);
                return (true, false);

            case (KeyModifiers.Control, Key.N):
                commands.AddCmd.Execute(layerManager);
                return (true, true);

            case (KeyModifiers.Control, Key.D):
                await commands.DuplicateCmd.Execute(layerManager);
                return (true, true);

            case (KeyModifiers.Control, Key.Up):
                commands.MoveStepCmd.Execute(layerManager, -1);
                return (true, true);

            case (KeyModifiers.Control, Key.Down):
                commands.MoveStepCmd.Execute(layerManager, 1);
                return (true, true);

            case (KeyModifiers.Control, Key.G):
                commands.GroupCmd.Execute(layerManager);
                return (true, true);

            case (KeyModifiers.Control, Key.C):
                await commands.CopyCmd.Execute(layerManager);
                return (true, true);

            case (KeyModifiers.Control, Key.V):
                await commands.PasteCmd.Execute(layerManager);
                return (true, true);

            case (KeyModifiers.None, Key.Delete):
                commands.DeleteCmd.Execute(layerManager);
                return (true, true);

            case (KeyModifiers.None, Key.Escape):
                if (cancelActiveStroke())
                {
                    return (true, true);
                }
                onCancel();
                return (true, true);

            case (KeyModifiers.None, Key.Enter):
                onConfirm();
                return (true, true);

            case (KeyModifiers.None, Key.B):
                viewModel?.Tools.SelectedTool = Models.Tools.ToolType.Pen;
                return (true, true);

            case (KeyModifiers.None, Key.I):
                viewModel?.Tools.SelectedTool = Models.Tools.ToolType.ColorPicker;
                return (true, true);

            case (KeyModifiers.None, Key.F):
                viewModel?.Tools.SelectedTool = Models.Tools.ToolType.PaintBucket;
                return (true, true);

            case (KeyModifiers.None, Key.E):
                viewModel?.Tools.SelectedTool = Models.Tools.ToolType.Eraser;
                return (true, true);

            case (KeyModifiers.None, Key.H):
                viewModel?.Tools.SelectedTool = Models.Tools.ToolType.Hand;
                return (true, true);

            default:
                return (false, false);
        }
    }
}
