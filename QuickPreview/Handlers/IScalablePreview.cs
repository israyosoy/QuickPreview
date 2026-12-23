namespace QuickPreview.Handlers;

// Content that has a fixed size in the window and must fill the screen in fullscreen.
public interface IScalablePreview
{
    void SetFullscreen(bool fullscreen);
}
