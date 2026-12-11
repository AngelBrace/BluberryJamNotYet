using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace BluberryJam;

// One element per word. A search mark is drawn as runs inside the same block.
// The shadow copy is a second PieceText with Shade set, placed behind the first.
sealed class PieceText : TextBlock
{
    public static readonly DependencyProperty ShadeProperty = DependencyProperty.Register(
        nameof(Shade), typeof(bool), typeof(PieceText),
        new PropertyMetadata(false, (d, _) => ((PieceText)d).Apply()));

    public bool Shade
    {
        get => (bool)GetValue(ShadeProperty);
        set => SetValue(ShadeProperty, value);
    }

    ChatPiece? _piece;

    public PieceText()
    {
        DataContextChanged += (_, e) => Watch(e.NewValue as ChatPiece);
    }

    void Watch(ChatPiece? piece)
    {
        if (ReferenceEquals(piece, _piece))
            return;
        if (_piece != null)
            PropertyChangedEventManager.RemoveHandler(_piece, Changed, "");
        _piece = piece;
        if (_piece != null)
            PropertyChangedEventManager.AddHandler(_piece, Changed, "");
        Apply();
    }

    void Changed(object? sender, PropertyChangedEventArgs e) => Apply();

    void Apply()
    {
        var piece = _piece;
        if (piece == null)
        {
            Text = "";
            return;
        }

        var shade = Shade;
        if (piece.FontSize > 0)
            FontSize = piece.FontSize;
        FontWeight = piece.Weight;
        FontStyle = piece.FontStyle;
        TextDecorations = shade || !piece.Underline ? null : System.Windows.TextDecorations.Underline;
        Foreground = shade ? piece.ShadowBrush : piece.Foreground;
        Background = shade ? null : piece.HighlightBrush;
        ToolTip = shade || string.IsNullOrEmpty(piece.Tip) ? null : piece.Tip;
        Visibility = shade && !piece.Shadow ? Visibility.Collapsed : Visibility.Visible;

        if (piece.ShowHighlight != Visibility.Visible)
        {
            Text = piece.Text;
            return;
        }

        Inlines.Clear();
        Inlines.Add(new Run(piece.Before));
        var match = new Run(piece.Match);
        if (shade)
        {
            match.Foreground = Brushes.Transparent;
        }
        else
        {
            match.Background = Brushes.Orange;
            match.Foreground = Brushes.Black;
        }
        Inlines.Add(match);
        Inlines.Add(new Run(piece.After));
    }
}

// Each piece gets only the elements its kind needs.
sealed class PieceTemplates : DataTemplateSelector
{
    public DataTemplate? Word { get; set; }
    public DataTemplate? ShadowWord { get; set; }
    public DataTemplate? Name { get; set; }
    public DataTemplate? Link { get; set; }
    public DataTemplate? Picture { get; set; }
    public DataTemplate? Berry { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container)
    {
        if (item is not ChatPiece piece)
            return base.SelectTemplate(item, container);
        if (piece.IsBerry)
            return Berry;
        if (piece.ShowName == Visibility.Visible)
            return Name;
        if (piece.ShowLink == Visibility.Visible)
            return Link;
        if (piece.ShowImage == Visibility.Visible)
            return Picture;
        return piece.Shadow ? ShadowWord : Word;
    }
}
