using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrePoMax.Persistence;

public sealed record FieldFilterDefinition(
    string Type = "None",
    string Source = "AllNodes",
    int NumberOfLayers = 1,
    int NumberOfIterations = 1);

public sealed record DerivedFieldDefinition(
    string Name,
    string Kind,
    string? FieldName = null,
    string? ComponentName = null,
    string? Equation = null,
    string? Unit = null,
    string? BasedOn = null,
    Dictionary<string, double>? ItemLimits = null,
    string? CoordinateSystemName = null,
    FieldFilterDefinition? Filter1 = null,
    FieldFilterDefinition? Filter2 = null,
    string[]? RemovedComponents = null,
    string? Criterion = null);

public sealed record HistoryFilterDefinition(
    string Type = "None",
    string? Option = null);

public sealed record HistorySourceRef(string Set, string Field, string Component);

public sealed record DerivedHistoryDefinition(
    string Name,
    string Kind,
    string? FieldName = null,
    string[]? ComponentNames = null,
    string? RegionType = null,
    string? RegionName = null,
    int[]? SelectionIds = null,
    int? StepId = null,
    int? IncrementId = null,
    string? OutputNodeCoordinates = null,
    string? ComplexResultType = null,
    double? ComplexAngleDeg = null,
    bool Harmonic = false,
    string? Equation = null,
    string? Unit = null,
    string? IntegralType = null,
    string? IntegralResult = null,
    string? DeformationVariableName = null,
    string? CrossSection = null,
    double? Thickness = null,
    HistorySourceRef[]? Sources = null,
    HistorySourceRef? Source = null,
    string? EntryName = null,
    HistorySourceRef? XSource = null,
    HistorySourceRef? YSource = null,
    double[][]? DataPoints = null,
    string[]? YColumnNames = null,
    string? XAxisUnit = null,
    string? YAxisUnit = null,
    HistoryFilterDefinition? Filter1 = null,
    HistoryFilterDefinition? Filter2 = null);

public sealed record HistoryCommandRecord(
    Guid CommandId,
    string Operation,
    string TargetName,
    string? NewName,
    DerivedHistoryDefinition? Definition,
    string? ResultSetName,
    DateTimeOffset RecordedUtc);

public sealed record ComplexViewSettings(
    string Type = "Real",
    double AngleDeg = 0);

public sealed record ResultAnnotationDefinition(
    string Id,
    string Name,
    int NodeId,
    string Text,
    bool Visible = true,
    double[]? Offset = null);

public sealed record ResultTransformationDefinition(
    string Name,
    string Kind,
    bool Visible = true,
    double[]? Point = null,
    double[]? Normal = null,
    double[]? StartPoint = null,
    double[]? EndPoint = null,
    double[]? AxisPoint1 = null,
    double[]? AxisPoint2 = null,
    double? AngleDeg = null,
    int? NumberOfItems = null);

public sealed record SectionPlaneSettings(
    bool Enabled,
    double[] Point,
    double[] Normal);

public sealed record ResultViewSettings(
    string PlotMode = "ColorContours",
    string ColorMap = "CoolToWarm",
    bool LegendAuto = true,
    double? LegendMin = null,
    double? LegendMax = null,
    int LegendSteps = 12,
    bool ShowUndeformedOverlay = false,
    bool ShowMinMaxAnnotations = false,
    bool TransformationsVisible = true,
    SectionPlaneSettings? SectionPlane = null);

public sealed record PostProcessingState(
    int Version,
    ComplexViewSettings Complex,
    DerivedFieldDefinition[] DerivedFields,
    DerivedHistoryDefinition[] DerivedHistories,
    HistoryCommandRecord[] HistoryJournal,
    ResultAnnotationDefinition[] Annotations,
    ResultTransformationDefinition[] Transformations,
    ResultViewSettings ViewSettings)
{
    public const int CurrentVersion = 1;
    public const int MaximumBytes = 16 * 1024 * 1024;

    public static PostProcessingState Empty => new(
        CurrentVersion,
        new ComplexViewSettings(),
        [],
        [],
        [],
        [],
        [],
        new ResultViewSettings());

    public bool IsDefault =>
        string.Equals(Complex.Type, "Real", StringComparison.OrdinalIgnoreCase) &&
        Math.Abs(Complex.AngleDeg) < 1e-12 &&
        DerivedFields.Length == 0 &&
        DerivedHistories.Length == 0 &&
        HistoryJournal.Length == 0 &&
        Annotations.Length == 0 &&
        Transformations.Length == 0 &&
        string.Equals(ViewSettings.PlotMode, "ColorContours", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(ViewSettings.ColorMap, "CoolToWarm", StringComparison.OrdinalIgnoreCase) &&
        ViewSettings.LegendAuto &&
        ViewSettings.LegendMin == null &&
        ViewSettings.LegendMax == null &&
        !ViewSettings.ShowUndeformedOverlay &&
        !ViewSettings.ShowMinMaxAnnotations &&
        ViewSettings.TransformationsVisible &&
        ViewSettings.SectionPlane == null;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        WriteIndented = true,
    };

    public static byte[] Serialize(PostProcessingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(state with { Version = CurrentVersion }, JsonOptions);
        if (bytes.Length > MaximumBytes)
            throw new InvalidDataException("Post-processing state exceeds size limit.");
        return bytes;
    }

    public static PostProcessingState Deserialize(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0 || bytes.Length > MaximumBytes)
            throw new InvalidDataException("Post-processing state payload has an invalid size.");
        PostProcessingState? parsed;
        try { parsed = JsonSerializer.Deserialize<PostProcessingState>(bytes, JsonOptions); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid post-processing state JSON.", ex); }
        if (parsed == null || parsed.Version != CurrentVersion)
            throw new InvalidDataException("Unsupported post-processing state version.");
        return Normalize(parsed);
    }

    public static PostProcessingState Normalize(PostProcessingState? state)
    {
        if (state == null) return Empty;
        return new PostProcessingState(
            CurrentVersion,
            state.Complex ?? new ComplexViewSettings(),
            state.DerivedFields ?? [],
            state.DerivedHistories ?? [],
            state.HistoryJournal ?? [],
            state.Annotations ?? [],
            state.Transformations ?? [],
            state.ViewSettings ?? new ResultViewSettings());
    }
}
