namespace Andor.Admin.SharedUi.Components.Ui;

/// <summary>Shared utility-class recipes for cases BlazorBlueprint has no variant for.</summary>
public static class UiClasses
{
    /// <summary>Brand CTA (AdasIT Purple). Only for <em>Sign in</em> and <em>Save</em> – DESIGN.md §4.2 / §11.1.</summary>
    public const string BrandButton = "bg-brand text-brand-foreground shadow-xs hover:bg-brand-hover";

    /// <summary>Card surface per DESIGN.md §7 (20 px padding is applied by the content).</summary>
    public const string Card = "rounded-xl border border-border bg-card text-card-foreground shadow-card";

    /// <summary>Card header row: <c>px-5 py-4</c> with a bottom border.</summary>
    public const string CardHeader = "flex items-center justify-between gap-4 border-b border-border px-5 py-4";
}