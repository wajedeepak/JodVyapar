using JodVyapar.Api.Infrastructure.Data;

namespace JodVyapar.Api.Features.Reference;

public class State : AuditableEntity
{
    public required string Name { get; set; }

    /// <summary>Two-letter state/UT code, e.g. "MH".</summary>
    public required string Code { get; set; }

    public bool IsUnionTerritory { get; set; }

    public List<City> Cities { get; set; } = [];
}

public class City : AuditableEntity
{
    public Guid StateId { get; set; }
    public State State { get; set; } = null!;

    public required string Name { get; set; }
}

/// <summary>
/// Unit of measure for prices and quantities. Rows are seeded by Database/04_Products.sql; group and factor by
/// Database/09_UnitsVerificationOutcome.sql. Deals always stay in the product's unit: conversion is only used
/// by the buyer search price filter and the matching price rule.
/// </summary>
public class Unit : AuditableEntity
{
    public required string Name { get; set; }
    public required string Symbol { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>One of <see cref="UnitGroups"/>, or null: a unit with no conversion that only matches itself (box, carton, set).</summary>
    public string? UnitGroup { get; set; }

    /// <summary>How many base units (gram, millilitre, metre, square metre, piece) one of this unit is.</summary>
    public decimal ToBaseFactor { get; set; } = 1;
}

/// <summary>Unit groups. Prices convert only within one group.</summary>
public static class UnitGroups
{
    public const string Mass = "Mass";
    public const string Volume = "Volume";
    public const string Length = "Length";
    public const string Area = "Area";
    public const string Count = "Count";
}

/// <summary>A unit's group and factor, for price conversion.</summary>
public readonly record struct UnitScale(Guid UnitId, string? Group, decimal Factor)
{
    /// <summary>Same unit, or both in the same (non-null) group.</summary>
    public bool IsCompatibleWith(UnitScale other) =>
        UnitId == other.UnitId || (Group is not null && string.Equals(Group, other.Group, StringComparison.Ordinal));

    /// <summary>A price per <c>this</c> unit expressed per <paramref name="target"/> unit. Only for compatible units.</summary>
    public decimal ConvertPriceTo(UnitScale target, decimal pricePerThisUnit) =>
        UnitId == target.UnitId ? pricePerThisUnit : pricePerThisUnit * target.Factor / Factor;
}

/// <summary>Two-level tree: top-level categories have no ParentId, subcategories point to their parent.</summary>
public class Category : AuditableEntity
{
    public Guid? ParentId { get; set; }
    public Category? Parent { get; set; }
    public List<Category> Children { get; set; } = [];

    public required string Name { get; set; }
    public required string Slug { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}
