using System;
using System.Windows;
using System.Windows.Controls;

namespace ReliquaryCobblestone
{
    public sealed class CenteredCardPanel : WrapPanel
    {
        protected override Size MeasureOverride(Size available)
        {
            var width = Math.Min(ItemWidth, available.Width);
            if (InternalChildren.Count == 0 || width <= 0) return new Size();
            var columns = Columns(available.Width, width);
            double height = 0, rowHeight = 0;
            for (var index = 0; index < InternalChildren.Count; index++)
            {
                var child = InternalChildren[index];
                child.Measure(new Size(width, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
                if ((index + 1) % columns == 0 || index + 1 == InternalChildren.Count)
                {
                    height += rowHeight;
                    rowHeight = 0;
                }
            }
            return new Size(columns * width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var width = Math.Min(ItemWidth, finalSize.Width);
            if (InternalChildren.Count == 0 || width <= 0) return finalSize;
            var columns = Columns(finalSize.Width, width);
            double top = 0;
            for (var index = 0; index < InternalChildren.Count; index += columns)
            {
                var count = Math.Min(columns, InternalChildren.Count - index);
                double rowHeight = 0;
                for (var offset = 0; offset < count; offset++)
                    rowHeight = Math.Max(rowHeight, InternalChildren[index + offset].DesiredSize.Height);
                var left = (finalSize.Width - count * width) / 2;
                for (var offset = 0; offset < count; offset++)
                    InternalChildren[index + offset].Arrange(new Rect(left + offset * width, top, width, rowHeight));
                top += rowHeight;
            }
            return finalSize;
        }

        private int Columns(double available, double cardWidth) => (int)Math.Min(InternalChildren.Count,
            Math.Max(1, Math.Floor(available / cardWidth)));
    }
}
