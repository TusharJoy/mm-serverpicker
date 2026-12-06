using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using System.Linq;

namespace ServerPickerX.Views.Shell
{
    public partial class GamePickerView : UserControl
    {
        public GamePickerView()
        {
            InitializeComponent();
        }

        private void OnRootSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            UniformGrid? grid = this.GetVisualDescendants().OfType<UniformGrid>().FirstOrDefault();
            if (grid == null)
            {
                return;
            }

            double width = e.NewSize.Width;
            int targetColumns = width >= 840 ? 4 : (width >= 520 ? 2 : 1);
            if (grid.Columns != targetColumns)
            {
                grid.Columns = targetColumns;
            }
        }
    }
}
