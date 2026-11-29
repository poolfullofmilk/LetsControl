namespace LetsControl.Data.ViewModels;

public readonly record struct ScreenBounds(
    string Device,
    int Left,
    int Top,
    int Width,
    int Height,
    string Name = "",
    int RefreshRate = 60
);
