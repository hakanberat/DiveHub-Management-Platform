using System.ComponentModel.DataAnnotations;

namespace DiveHub.Domain;

public sealed class DiveLogEntry
{
    public long Id { get; set; }
    public Guid UserId { get; set; }
    public int DiveNumber { get; set; }
    public DateOnly DiveDate { get; set; }

    [MaxLength(200)]
    public string DiveSite { get; set; } = "";

    [MaxLength(200)]
    public string? Location { get; set; }

    public TimeOnly? EntryTime { get; set; }
    public TimeOnly? ExitTime { get; set; }
    public decimal MaxDepthMeters { get; set; }
    public int BottomTimeMinutes { get; set; }
    public int? SurfaceIntervalMinutes { get; set; }
    public decimal? WaterTemperatureCelsius { get; set; }
    public decimal? VisibilityMeters { get; set; }

    [MaxLength(80)]
    public string? GasMixture { get; set; }

    public int? CylinderStartPressureBar { get; set; }
    public int? CylinderEndPressureBar { get; set; }

    [MaxLength(80)]
    public string? SuitType { get; set; }

    [MaxLength(80)]
    public string? SuitLength { get; set; }

    public decimal? SuitThicknessMm { get; set; }
    public decimal? WeightKg { get; set; }

    [MaxLength(2000)]
    public string? EquipmentConfiguration { get; set; }

    [MaxLength(200)]
    public string? DiveBuddy { get; set; }

    [MaxLength(200)]
    public string? DiveInstructor { get; set; }

    [MaxLength(1000)]
    public string? DiveConditions { get; set; }

    [MaxLength(4000)]
    public string? Notes { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public byte[] RowVersion { get; set; } = [];
}
