using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Parking;

// World coordinates in tile pixels at the current zoom level.
internal sealed class MapCamera
{
    public int Zoom { get; private set; } = 15;
    public Point Center { get; private set; }
    public const int MinZoom=11, MaxZoom=18;

    public void Set(Point point,int zoom)
    {
        Zoom=Math.Clamp(zoom,MinZoom,MaxZoom);
        double size=256*(1<<Zoom);
        Center=new Point(Math.Clamp(point.X,0,size),Math.Clamp(point.Y,0,size));
    }
    public void Pan(Vector movement) => Set(Center-movement,Zoom);
    public void Scale(int steps,Vector anchor)
    {
        int target=Math.Clamp(Zoom+steps,MinZoom,MaxZoom);
        double factor=Math.Pow(2,target-Zoom);
        var world=Center+anchor;
        Set(new Point(world.X*factor,world.Y*factor)-anchor,target);
    }
}

public partial class MainWindow
{
    readonly MapCamera camera=new();
    int zoom=>camera.Zoom;
    string? focusKey, pressedCode;
    Point? press;
    Point previous;
    bool dragged, doubleClick;
    int wheelDelta, selectionVersion;

    void ResetCamera(int level)
    {
        PauseMap();
        focusKey=null;
        camera.Set(new Point(),level);
    }
    void PauseMap()
    {
        selectionVersion++;
        wheelDelta=0;
        EndGesture();
    }
    void MapResized(object sender,SizeChangedEventArgs e)
    {
        if (ready && Viewport.IsVisible) DrawMap();
    }
    void CenterMap(object sender,RoutedEventArgs e)
    {
        if (current is not { Located:true } lot) return;
        PauseMap();
        camera.Set(Project(lot,zoom),zoom);
        DrawMap();
    }
    void Zoom(object sender,RoutedEventArgs e) => ScaleMap(sender==ZoomIn?1:-1,new Vector());
    void ScaleMap(int steps,Vector anchor)
    {
        if (focusKey==null) return;
        selectionVersion++;
        var before=zoom;
        camera.Scale(steps,anchor);
        if (zoom!=before) { AnimateZoom(before,anchor); DrawMap(); }
    }
    Vector FromCenter(Point point)=>point-new Point(Viewport.ActualWidth/2,Viewport.ActualHeight/2);
    void MapWheel(object sender,MouseWheelEventArgs e)
    {
        e.Handled=true;
        WheelAt(e.GetPosition(Viewport),e.Delta);
    }
    void WheelAt(Point point,int delta)
    {
        if (press!=null) return;
        if (Math.Sign(delta)!=Math.Sign(wheelDelta)) wheelDelta=0;
        wheelDelta+=delta;
        int steps=wheelDelta/Mouse.MouseWheelDeltaForOneLine;
        wheelDelta%=Mouse.MouseWheelDeltaForOneLine;
        if (steps!=0) ScaleMap(steps,FromCenter(point));
    }
    void MapDown(object sender,MouseButtonEventArgs e)
    {
        if (focusKey==null || !Viewport.CaptureMouse()) return;
        BeginGesture(e.GetPosition(Viewport),e.ClickCount,e.OriginalSource as DependencyObject);
        e.Handled=true;
    }
    void BeginGesture(Point point,int clicks,DependencyObject? hit)
    {
        selectionVersion++;
        press=previous=point;
        doubleClick=clicks==2;
        dragged=false;
        pressedCode=null;
        while (hit is Visual && hit!=Viewport)
        {
            if (hit is Border {Tag:string code}) { pressedCode=code; break; }
            hit=VisualTreeHelper.GetParent(hit);
        }
    }
    void MapMove(object sender,MouseEventArgs e)
    {
        if (press==null) return;
        if (e.LeftButton!=MouseButtonState.Pressed) { EndGesture(); return; }
        DragTo(e.GetPosition(Viewport));
    }
    void DragTo(Point point)
    {
        if (press is not Point start) return;
        if (!dragged && Math.Abs(point.X-start.X)<SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(point.Y-start.Y)<SystemParameters.MinimumVerticalDragDistance) return;
        dragged=true;
        Viewport.ForceCursor=true;
        Viewport.Cursor=Cursors.SizeAll;
        camera.Pan(point-previous);
        previous=point;
        DrawMap(false);
    }
    void MapUp(object sender,MouseButtonEventArgs e)
    {
        if (press==null) return;
        FinishGesture(e.GetPosition(Viewport));
        e.Handled=true;
    }
    void FinishGesture(Point point)
    {
        DragTo(point);
        bool click=!dragged;
        string? code=pressedCode;
        EndGesture();
        if (!click) return;
        if (doubleClick) ScaleMap(1,FromCenter(point));
        else if (code!=null && code.StartsWith("#group")) ScaleMap(1,FromCenter(point));
        else if (code!=null) _=SelectPin(code,selectionVersion);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern uint GetDoubleClickTime();
    async Task SelectPin(string code,int version)
    {
        // Let a second click zoom without centering on the first pin.
        await Task.Delay((int)GetDoubleClickTime());
        if (!ready || version!=selectionVersion || !Viewport.IsVisible || !visible.Any(l=>l.Code==code)) return;
        focusKey=null;
        Display(code);
    }
    void MapLost(object sender,MouseEventArgs e) => EndGesture();
    void EndGesture()
    {
        press=null;
        Viewport.ForceCursor=false;
        Viewport.Cursor=Cursors.Hand;
        if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
    }
}
