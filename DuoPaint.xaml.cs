using Microsoft.Win32;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BluberryJam;

public partial class DuoPaint : UserControl
{
    private enum ActiveTool { Brush, Blur, Eraser }

    private const int CanvasWidth = 760;
    private const int CanvasHeight = 580;

    private readonly SKBitmap[] _layers = new SKBitmap[3];
    private readonly SKCanvas[] _layerCanvases = new SKCanvas[3];
    private readonly Stack<byte[]>[] _undoStacks = new Stack<byte[]>[3];
    private int _activeLayerIndex;

    private ActiveTool _currentTool = ActiveTool.Brush;
    private bool _isDrawing;
    private SKPoint _lastCanvasPoint;
    private SKColor _activeColor = new(17, 17, 17);

    private float _zoom = 1f;
    private SKPoint _panOffset;
    private bool _viewInitialized;
    private bool _isSpacePressed;
    private bool _isPanning;
    private Point _lastScreenMousePos;

    private float _hue;
    private float _saturation;
    private float _value = 0.95f;
    private bool _isPickingWheel;
    private float _wheelScale = 1f;

    public DuoPaint()
    {
        InitializeComponent();
        InitializeLayers();
        SliderValue.Value = _value;
    }

    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Space)
        {
            if (!_isSpacePressed)
            {
                _isSpacePressed = true;
                if (!_isDrawing)
                    Cursor = Cursors.Hand;
            }

            return true;
        }

        var control = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        if (e.Key == Key.Z && control)
        {
            Undo();
            return true;
        }

        if (control && e.Key is Key.D0 or Key.NumPad0)
        {
            CenterCanvas();
            return true;
        }

        return false;
    }

    public bool HandleKeyUp(KeyEventArgs e)
    {
        if (e.Key != Key.Space)
            return false;
        _isSpacePressed = false;
        if (!_isPanning)
            Cursor = Cursors.Arrow;
        return true;
    }

    private void InitializeLayers()
    {
        for (var i = 0; i < 3; i++)
        {
            _layers[i] = new SKBitmap(CanvasWidth, CanvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
            _layerCanvases[i] = new SKCanvas(_layers[i]);
            _layerCanvases[i].Clear(SKColors.Transparent);
            _undoStacks[i] = new Stack<byte[]>();
        }
    }

    private void CenterCanvas()
    {
        if (SkiaCanvas.ActualWidth <= 0 || SkiaCanvas.ActualHeight <= 0)
            return;
        _zoom = 1f;
        _panOffset = new SKPoint(
            (float)(SkiaCanvas.ActualWidth - CanvasWidth) / 2f,
            (float)(SkiaCanvas.ActualHeight - CanvasHeight) / 2f);
        UpdateZoomLabel();
        SkiaCanvas.InvalidateVisual();
    }

    private void SkiaCanvas_PaintSurface(object sender, SKPaintSurfaceEventArgs e)
    {
        if (!_viewInitialized && SkiaCanvas.ActualWidth > 0)
        {
            _viewInitialized = true;
            _panOffset = new SKPoint(
                (float)(SkiaCanvas.ActualWidth - CanvasWidth) / 2f,
                (float)(SkiaCanvas.ActualHeight - CanvasHeight) / 2f);
        }

        var surface = e.Surface.Canvas;
        surface.Clear(new SKColor(45, 45, 48));
        var dpiScaleX = (float)(e.Info.Width / Math.Max(1.0, SkiaCanvas.ActualWidth));
        var dpiScaleY = (float)(e.Info.Height / Math.Max(1.0, SkiaCanvas.ActualHeight));
        surface.Save();
        surface.Scale(dpiScaleX, dpiScaleY);
        surface.Translate(_panOffset.X, _panOffset.Y);
        surface.Scale(_zoom);

        using (var shadowPaint = new SKPaint { Color = new SKColor(15, 15, 15, 140) })
            surface.DrawRect(6, 6, CanvasWidth, CanvasHeight, shadowPaint);
        using (var paperPaint = new SKPaint { Color = SKColors.White })
            surface.DrawRect(0, 0, CanvasWidth, CanvasHeight, paperPaint);
        for (var i = 0; i < 3; i++)
            surface.DrawBitmap(_layers[i], 0, 0);
        surface.Restore();
    }

    private SKPoint ScreenToCanvas(Point screenPt)
    {
        var cx = ((float)screenPt.X - _panOffset.X) / _zoom;
        var cy = ((float)screenPt.Y - _panOffset.Y) / _zoom;
        return new SKPoint(cx, cy);
    }

    private void Canvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var mousePos = e.GetPosition(SkiaCanvas);
        var zoomFactor = e.Delta > 0 ? 1.15f : 1f / 1.15f;
        var newZoom = Math.Clamp(_zoom * zoomFactor, 0.25f, 8f);
        var ratio = newZoom / _zoom;
        _panOffset.X = (float)mousePos.X - ((float)mousePos.X - _panOffset.X) * ratio;
        _panOffset.Y = (float)mousePos.Y - ((float)mousePos.Y - _panOffset.Y) * ratio;
        _zoom = newZoom;
        UpdateZoomLabel();
        SkiaCanvas.InvalidateVisual();
        e.Handled = true;
    }

    private void UpdateZoomLabel()
    {
        TxtZoomStatus.Text = $"Zoom: {Math.Round(_zoom * 100)}% (Space+Drag Pan)";
    }

    private void ResetView_Click(object sender, RoutedEventArgs e) => CenterCanvas();

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var screenPos = e.GetPosition(SkiaCanvas);
        if (e.MiddleButton == MouseButtonState.Pressed
            || (_isSpacePressed && e.LeftButton == MouseButtonState.Pressed))
        {
            _isPanning = true;
            _lastScreenMousePos = screenPos;
            SkiaCanvas.CaptureMouse();
            Cursor = Cursors.SizeAll;
            e.Handled = true;
            return;
        }

        var canvasPos = ScreenToCanvas(screenPos);
        if (e.RightButton == MouseButtonState.Pressed)
        {
            PickColorAt(canvasPos);
            e.Handled = true;
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
            return;
        SaveUndoSnapshot(_activeLayerIndex);
        _isDrawing = true;
        _lastCanvasPoint = canvasPos;
        SkiaCanvas.CaptureMouse();
        DrawDab(_lastCanvasPoint);
        SkiaCanvas.InvalidateVisual();
        e.Handled = true;
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        var screenPos = e.GetPosition(SkiaCanvas);
        if (_isPanning)
        {
            _panOffset.X += (float)(screenPos.X - _lastScreenMousePos.X);
            _panOffset.Y += (float)(screenPos.Y - _lastScreenMousePos.Y);
            _lastScreenMousePos = screenPos;
            SkiaCanvas.InvalidateVisual();
            return;
        }

        if (!_isDrawing)
            return;
        var current = ScreenToCanvas(screenPos);
        DrawStrokeLine(_lastCanvasPoint, current);
        _lastCanvasPoint = current;
        SkiaCanvas.InvalidateVisual();
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e) => EndStroke();

    private void Canvas_MouseLeave(object sender, MouseEventArgs e) => EndStroke();

    private void EndStroke()
    {
        if (_isPanning)
        {
            _isPanning = false;
            SkiaCanvas.ReleaseMouseCapture();
            Cursor = _isSpacePressed ? Cursors.Hand : Cursors.Arrow;
        }

        if (_isDrawing)
        {
            _isDrawing = false;
            SkiaCanvas.ReleaseMouseCapture();
        }
    }

    private void DrawStrokeLine(SKPoint p1, SKPoint p2)
    {
        var dist = SKPoint.Distance(p1, p2);
        var stepSize = Math.Max(1f, (float)SliderSize.Value * 0.15f);
        var steps = (int)Math.Ceiling(dist / stepSize);
        for (var i = 1; i <= steps; i++)
        {
            var t = (float)i / steps;
            DrawDab(new SKPoint(p1.X + (p2.X - p1.X) * t, p1.Y + (p2.Y - p1.Y) * t));
        }
    }

    private void DrawDab(SKPoint center)
    {
        var activeCanvas = _layerCanvases[_activeLayerIndex];
        var radius = (float)SliderSize.Value / 2f;
        var alpha = (byte)(SliderOpacity.Value * 255);
        var hardness = (float)SliderHardness.Value;
        if (_currentTool == ActiveTool.Blur)
        {
            ApplySmudgeBlur(activeCanvas, center, radius);
            return;
        }

        var centerColor = _currentTool == ActiveTool.Eraser
            ? new SKColor(0, 0, 0, alpha)
            : _activeColor.WithAlpha(alpha);
        using var paint = new SKPaint
        {
            IsAntialias = true,
            BlendMode = _currentTool == ActiveTool.Eraser ? SKBlendMode.DstOut : SKBlendMode.SrcOver,
            Shader = SKShader.CreateRadialGradient(
                center,
                radius,
                new[] { centerColor, centerColor.WithAlpha(0) },
                new[] { hardness, 1f },
                SKShaderTileMode.Clamp)
        };
        activeCanvas.DrawCircle(center, radius, paint);
    }

    private void ApplySmudgeBlur(SKCanvas canvas, SKPoint center, float radius)
    {
        canvas.Save();
        using var clipPath = new SKPath();
        clipPath.AddCircle(center.X, center.Y, radius);
        canvas.ClipPath(clipPath, antialias: true);
        var blurSigma = Math.Max(1.5f, radius * 0.25f);
        using var blurPaint = new SKPaint
        {
            ImageFilter = SKImageFilter.CreateBlur(blurSigma, blurSigma),
            Color = SKColors.White.WithAlpha((byte)(SliderOpacity.Value * 255))
        };
        canvas.DrawBitmap(_layers[_activeLayerIndex], 0, 0, blurPaint);
        canvas.Restore();
    }

    private void PickColorAt(SKPoint pos)
    {
        var x = Math.Clamp((int)pos.X, 0, CanvasWidth - 1);
        var y = Math.Clamp((int)pos.Y, 0, CanvasHeight - 1);
        using var tempBitmap = new SKBitmap(1, 1);
        using var tempCanvas = new SKCanvas(tempBitmap);
        tempCanvas.Clear(SKColors.White);
        for (var i = 0; i < 3; i++)
            tempCanvas.DrawBitmap(_layers[i], -x, -y);
        var picked = tempBitmap.GetPixel(0, 0);
        SetColorFromRgb(picked.Red, picked.Green, picked.Blue);
    }

    private void ColorWheel_PaintSurface(object sender, SKPaintSurfaceEventArgs e)
    {
        _wheelScale = (float)(e.Info.Width / Math.Max(1.0, ColorWheelCanvas.ActualWidth));
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var cx = e.Info.Width / 2f;
        var cy = e.Info.Height / 2f;
        var radius = Math.Min(cx, cy) - 6f;
        var hueColors = new SKColor[361];
        for (var i = 0; i <= 360; i++)
            hueColors[i] = SKColor.FromHsv(i % 360, 100f, _value * 100f);
        using (var sweepPaint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateSweepGradient(new SKPoint(cx, cy), hueColors)
        })
            canvas.DrawCircle(cx, cy, radius, sweepPaint);

        var centerGray = SKColor.FromHsv(0, 0, _value * 100f);
        using (var satPaint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(
                new SKPoint(cx, cy),
                radius,
                new[] { centerGray, centerGray.WithAlpha(0) },
                SKShaderTileMode.Clamp)
        })
            canvas.DrawCircle(cx, cy, radius, satPaint);

        var angleRad = _hue * Math.PI / 180.0;
        var selX = cx + (float)(Math.Cos(angleRad) * (_saturation * radius));
        var selY = cy + (float)(Math.Sin(angleRad) * (_saturation * radius));
        using var ringBlack = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.Black, StrokeWidth = 3, IsAntialias = true };
        using var ringWhite = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.White, StrokeWidth = 1.5f, IsAntialias = true };
        canvas.DrawCircle(selX, selY, 6, ringBlack);
        canvas.DrawCircle(selX, selY, 6, ringWhite);
    }

    private void ColorWheel_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
            return;
        _isPickingWheel = true;
        ColorWheelCanvas.CaptureMouse();
        UpdateWheelFromMouse(e.GetPosition(ColorWheelCanvas));
    }

    private void ColorWheel_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isPickingWheel)
            UpdateWheelFromMouse(e.GetPosition(ColorWheelCanvas));
    }

    private void ColorWheel_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPickingWheel)
            return;
        _isPickingWheel = false;
        ColorWheelCanvas.ReleaseMouseCapture();
    }

    private void UpdateWheelFromMouse(Point pos)
    {
        var scale = _wheelScale <= 0 ? 1f : _wheelScale;
        var cx = ColorWheelCanvas.ActualWidth * scale / 2.0;
        var cy = ColorWheelCanvas.ActualHeight * scale / 2.0;
        var radius = Math.Min(cx, cy) - 4.0;
        var dx = pos.X * scale - cx;
        var dy = pos.Y * scale - cy;
        var dist = Math.Sqrt(dx * dx + dy * dy);
        _saturation = (float)Math.Clamp(radius <= 0 ? 0 : dist / radius, 0.0, 1.0);
        var angle = Math.Atan2(dy, dx) * (180.0 / Math.PI);
        if (angle < 0)
            angle += 360.0;
        _hue = (float)angle;
        ApplyHsvColor();
    }

    private void SliderValue_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ColorWheelCanvas == null || SliderValue == null)
            return;
        _value = (float)SliderValue.Value;
        ApplyHsvColor();
    }

    private void ApplyHsvColor()
    {
        _activeColor = SKColor.FromHsv(_hue, _saturation * 100f, _value * 100f);
        ActiveColorPreview.Background = new SolidColorBrush(Color.FromRgb(_activeColor.Red, _activeColor.Green, _activeColor.Blue));
        ColorWheelCanvas.InvalidateVisual();
        if (_currentTool == ActiveTool.Eraser)
            Tool_Click(BtnBrush, new RoutedEventArgs());
    }

    private void SetColorFromRgb(byte r, byte g, byte b)
    {
        var color = new SKColor(r, g, b);
        color.ToHsv(out var h, out var s, out var v);
        _hue = h;
        _saturation = s / 100f;
        _value = v / 100f;
        SliderValue.Value = _value;
        ApplyHsvColor();
    }

    private void SaveUndoSnapshot(int layerIndex)
    {
        var pixelCopy = _layers[layerIndex].Bytes;
        if (_undoStacks[layerIndex].Count >= 25)
        {
            var list = new List<byte[]>(_undoStacks[layerIndex]);
            list.RemoveAt(list.Count - 1);
            list.Reverse();
            _undoStacks[layerIndex] = new Stack<byte[]>(list);
        }

        _undoStacks[layerIndex].Push(pixelCopy);
    }

    private void Undo()
    {
        if (_undoStacks[_activeLayerIndex].Count == 0)
            return;
        var previousBytes = _undoStacks[_activeLayerIndex].Pop();
        Marshal.Copy(previousBytes, 0, _layers[_activeLayerIndex].GetPixels(), previousBytes.Length);
        _layers[_activeLayerIndex].NotifyPixelsChanged();
        SkiaCanvas.InvalidateVisual();
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();

    private void Tool_Click(object sender, RoutedEventArgs e)
    {
        var activeBg = new SolidColorBrush(Color.FromRgb(74, 144, 226));
        var defaultBg = new SolidColorBrush(Color.FromRgb(51, 51, 51));
        BtnBrush.Background = defaultBg;
        BtnBlur.Background = defaultBg;
        BtnEraser.Background = defaultBg;
        if (sender == BtnBrush)
        {
            _currentTool = ActiveTool.Brush;
            BtnBrush.Background = activeBg;
        }
        else if (sender == BtnBlur)
        {
            _currentTool = ActiveTool.Blur;
            BtnBlur.Background = activeBg;
        }
        else if (sender == BtnEraser)
        {
            _currentTool = ActiveTool.Eraser;
            BtnEraser.Background = activeBg;
        }
    }

    private void Color_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Background: SolidColorBrush brush })
            return;
        SetColorFromRgb(brush.Color.R, brush.Color.G, brush.Color.B);
        Tool_Click(BtnBrush, new RoutedEventArgs());
    }

    private void Layer_Checked(object sender, RoutedEventArgs e)
    {
        if (RbLayer1 == null)
            return;
        if (RbLayer1.IsChecked == true)
            _activeLayerIndex = 0;
        else if (RbLayer2.IsChecked == true)
            _activeLayerIndex = 1;
        else if (RbLayer3.IsChecked == true)
            _activeLayerIndex = 2;
    }

    private void ClearLayer_Click(object sender, RoutedEventArgs e)
    {
        SaveUndoSnapshot(_activeLayerIndex);
        _layerCanvases[_activeLayerIndex].Clear(SKColors.Transparent);
        SkiaCanvas.InvalidateVisual();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "PNG Image|*.png", FileName = "DuoPaint.png" };
        if (dialog.ShowDialog() != true)
            return;
        using var finalBitmap = new SKBitmap(CanvasWidth, CanvasHeight);
        using var finalCanvas = new SKCanvas(finalBitmap);
        finalCanvas.Clear(SKColors.White);
        for (var i = 0; i < 3; i++)
            finalCanvas.DrawBitmap(_layers[i], 0, 0);
        using var image = SKImage.FromBitmap(finalBitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.OpenWrite(dialog.FileName);
        data.SaveTo(stream);
    }
}
