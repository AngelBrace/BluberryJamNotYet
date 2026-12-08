using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace BluberryJam;

// The log is the map. Only the rows on screen, plus a few spare rows on each side, exist.
// A row that leaves is recycled for the next one that arrives.
// The bottom row is the anchor. A new line follows only while stuck to the end.
// A floated panel can measure before the generator exists. That is a no-op.
sealed class ChatMapPanel : VirtualizingPanel, IScrollInfo
{
    // A wheel notch moves three rows, so a notch lands on rows that already exist.
    const int Spare = 4;

    ScrollViewer? _owner;
    int _offset;
    int _count;
    int _first;
    int _last = -1;
    int _builtFirst;
    int _builtLast = -1;
    double _viewportItems = 1;
    bool _stick = true;
    object? _anchor;

    public ChatMapPanel()
    {
        ClipToBounds = true;
    }

    public bool AtEnd => _stick;

    public void Stick()
    {
        _stick = true;
        _anchor = null;
        InvalidateMeasure();
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Remove:
            case NotifyCollectionChangedAction.Replace:
                if (args.ItemUICount > 0)
                    RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
                break;
            case NotifyCollectionChangedAction.Move:
                if (args.ItemUICount > 0)
                    RemoveInternalChildRange(args.OldPosition.Index, args.ItemUICount);
                break;
            case NotifyCollectionChangedAction.Reset:
                if (InternalChildren.Count > 0)
                    RemoveInternalChildRange(0, InternalChildren.Count);
                break;
        }

        if (!_stick)
            KeepAnchor(args);
        InvalidateMeasure();
    }

    void KeepAnchor(ItemsChangedEventArgs args)
    {
        var items = ItemsControl.GetItemsOwner(this)?.Items;
        if (items == null)
            return;
        var index = _anchor == null ? -1 : items.IndexOf(_anchor);
        if (index >= 0)
            _offset = index;
        else if (args.Action == NotifyCollectionChangedAction.Remove)
            _offset = Math.Max(0, _offset - args.ItemCount);
    }

    protected override Size MeasureOverride(Size available)
    {
        // Reading the children is what connects an items host to its generator.
        _ = InternalChildren;
        if (ItemContainerGenerator is not ItemContainerGenerator generator)
            return available;

        var items = ItemsControl.GetItemsOwner(this)?.Items;
        _count = items?.Count ?? 0;
        var width = double.IsInfinity(available.Width) ? ActualWidth : available.Width;
        var height = double.IsInfinity(available.Height) ? ActualHeight : available.Height;
        if (width < 1)
            width = 1;
        if (height < 1)
            height = 1;

        if (_count == 0 || items == null)
        {
            DropOutside(0, -1);
            _first = 0;
            _last = -1;
            _builtFirst = 0;
            _builtLast = -1;
            _viewportItems = 1;
            _anchor = null;
            _owner?.InvalidateScrollInfo();
            return available;
        }

        if (_stick)
            _offset = _count - 1;
        var start = Math.Clamp(_offset, 0, _count - 1);

        var used = 0.0;
        var first = start;
        for (var i = start; i >= 0; i--)
        {
            var row = RowHeight(generator, i, width);
            if (used > 0 && used + row > height + 0.5)
                break;
            used += row;
            first = i;
            if (used >= height - 0.5)
                break;
        }

        // At the top of the log, fill the screen downward instead of leaving a gap.
        while (first == 0 && used < height - 0.5 && start < _count - 1)
        {
            var row = RowHeight(generator, start + 1, width);
            if (used + row > height + 0.5)
                break;
            start++;
            used += row;
        }

        if (start >= _count - 1)
            _stick = true;

        var builtFirst = Math.Max(0, first - Spare);
        var builtLast = Math.Min(_count - 1, start + Spare);
        DropOutside(builtFirst, builtLast);
        for (var i = first - 1; i >= builtFirst; i--)
            RowHeight(generator, i, width);
        for (var i = start + 1; i <= builtLast; i++)
            RowHeight(generator, i, width);

        _first = first;
        _last = start;
        _builtFirst = builtFirst;
        _builtLast = builtLast;
        _offset = start;
        _anchor = _stick ? null : items[start];
        _viewportItems = Math.Max(1, start - first + 1);
        _owner?.InvalidateScrollInfo();
        return available;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var generator = ItemContainerGenerator;
        if (generator == null || _last < _first)
            return finalSize;

        var width = finalSize.Width;
        var used = 0.0;
        for (var i = _first; i <= _last; i++)
            used += Container(generator, i)?.DesiredSize.Height ?? 0;

        // A short log sits on the bottom edge. The top of a long log sits on the top edge.
        var top = _first == 0 && _last < _count - 1 ? 0 : Math.Max(0, finalSize.Height - used);
        var y = top;
        for (var i = _first; i <= _builtLast; i++)
        {
            var child = Container(generator, i);
            if (child == null)
                continue;
            var h = child.DesiredSize.Height;
            child.Arrange(new Rect(0, y, width, h));
            y += h;
        }

        y = top;
        for (var i = _first - 1; i >= _builtFirst; i--)
        {
            var child = Container(generator, i);
            if (child == null)
                continue;
            var h = child.DesiredSize.Height;
            y -= h;
            child.Arrange(new Rect(0, y, width, h));
        }
        return finalSize;
    }

    double RowHeight(IItemContainerGenerator generator, int index, double width)
    {
        var child = Realize(generator, index);
        if (child == null)
            return 24;
        child.Measure(new Size(width, double.PositiveInfinity));
        return child.DesiredSize.Height;
    }

    static bool Has(IItemContainerGenerator generator, int index)
    {
        if (generator is ItemContainerGenerator typed && typed.Status == GeneratorStatus.NotStarted)
            return false;
        var position = generator.GeneratorPositionFromIndex(index);
        return position.Offset == 0 && position.Index >= 0;
    }

    UIElement? Container(IItemContainerGenerator generator, int index)
    {
        var position = generator.GeneratorPositionFromIndex(index);
        if (position.Offset != 0 || position.Index < 0 || position.Index >= InternalChildren.Count)
            return null;
        return InternalChildren[position.Index];
    }

    UIElement? Realize(IItemContainerGenerator generator, int index)
    {
        try
        {
            return RealizeCore(generator, index);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return null;
        }
    }

    UIElement? RealizeCore(IItemContainerGenerator generator, int index)
    {
        if (Has(generator, index))
            return Container(generator, index);
        var position = generator.GeneratorPositionFromIndex(index);
        // An unrealized item sits just after the realized block that precedes it.
        var childIndex = position.Offset == 0 ? position.Index : position.Index + 1;
        using (generator.StartAt(position, GeneratorDirection.Forward, true))
        {
            if (generator.GenerateNext(out var fresh) is not UIElement child)
                return null;
            var placed = !fresh && ReferenceEquals(System.Windows.Media.VisualTreeHelper.GetParent(child), this);
            if (!placed)
            {
                if (childIndex >= 0 && childIndex < InternalChildren.Count)
                    InsertInternalChild(childIndex, child);
                else
                    AddInternalChild(child);
            }
            generator.PrepareItemContainer(child);
            FitTimerRow(child);
            return child;
        }
    }

    // A timer line lives in a shared list sometimes. Only the chat that started it keeps the row.
    void FitTimerRow(UIElement child)
    {
        if (child is not FrameworkElement element)
            return;
        var home = (element.DataContext as ChatMessage)?.TimerHome ?? "";
        var show = true;
        if (home.Length > 0)
        {
            var owner = ItemsControl.GetItemsOwner(this);
            show = owner == null || owner.Name == home;
        }

        var next = show ? Visibility.Visible : Visibility.Collapsed;
        if (element.Visibility != next)
            element.Visibility = next;
    }

    void DropOutside(int first, int last)
    {
        var generator = ItemContainerGenerator;
        if (generator == null)
            return;
        var recycler = generator as IRecyclingItemContainerGenerator;
        for (var i = InternalChildren.Count - 1; i >= 0; i--)
        {
            var position = new GeneratorPosition(i, 0);
            var index = generator.IndexFromGeneratorPosition(position);
            if (index >= first && index <= last)
                continue;
            if (recycler != null && index >= 0)
                recycler.Recycle(position, 1);
            else if (index >= 0)
                generator.Remove(position, 1);
            RemoveInternalChildRange(i, 1);
        }
    }

    public bool CanVerticallyScroll { get; set; } = true;
    public bool CanHorizontallyScroll { get; set; }
    public double ExtentWidth => 0;
    public double ExtentHeight => Math.Max(1, _count);
    public double ViewportWidth => 0;
    public double ViewportHeight => _viewportItems;
    public double HorizontalOffset => 0;
    public double VerticalOffset => _count == 0 ? 0 : _first;
    public ScrollViewer? ScrollOwner { get => _owner; set => _owner = value; }

    public void LineUp() => Move(-1);
    public void LineDown() => Move(1);
    public void LineLeft() { }
    public void LineRight() { }
    public void PageUp() => Move(-(int)_viewportItems);
    public void PageDown() => Move((int)_viewportItems);
    public void PageLeft() { }
    public void PageRight() { }
    public void MouseWheelUp() => Move(-3);
    public void MouseWheelDown() => Move(3);
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
    public void SetHorizontalOffset(double offset) { }

    // The scroll bar speaks in top rows. The panel keeps the bottom row.
    public void SetVerticalOffset(double offset)
    {
        if (double.IsNaN(offset))
            return;
        var viewport = Math.Max(1, (int)_viewportItems);
        var top = (int)Math.Clamp(offset, 0, Math.Max(0, _count - 1));
        SetBottom(top + viewport - 1);
    }

    void Move(int delta) => SetBottom((_stick ? _count - 1 : _offset) + delta);

    void SetBottom(int bottom)
    {
        var next = Math.Clamp(bottom, 0, Math.Max(0, _count - 1));
        var stick = _count == 0 || next >= _count - 1;
        if (next == _offset && stick == _stick)
            return;
        _stick = stick;
        _offset = next;
        if (stick)
            _anchor = null;
        InvalidateMeasure();
    }

    public Rect MakeVisible(System.Windows.Media.Visual visual, Rect rectangle) => rectangle;
}
