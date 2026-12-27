namespace PPTBoard.Ink;

public readonly record struct InkPoint(double X, double Y, float Pressure = 0.5f, double TimeMs = 0.0);
