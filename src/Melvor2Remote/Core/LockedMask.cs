namespace Melvor2Remote.Core;

/// <summary>
/// Hides what a locked entry is, to the same degree as the game does on that page. Done before sending, so the
/// phone never receives the hidden details. Each page's rule was read from the game's own views: shop purchases,
/// combat areas, slayer masters, skills and seeds keep their name while locked, so they are not masked.
/// </summary>
public static class LockedMask
{
    /// <summary>The name of a thieving target or agility course the player has not unlocked.</summary>
    public const string Unknown = "???";

    public static string Name(bool zh) => zh ? "鎖定" : "Locked";

    /// <param name="keepShape">True where the game shows the artwork as a black silhouette, false where it shows none.</param>
    public static SkillRecipeDto Apply(SkillRecipeDto recipe, string name, bool keepShape)
    {
        return new SkillRecipeDto
        {
            Id = recipe.Id,
            CategoryId = recipe.CategoryId,
            Name = name,
            IconUrl = keepShape ? recipe.IconUrl : null,
            IsSilhouette = keepShape,
            IsMasked = true,
            IsLocked = true,
            UnlockConditions = recipe.UnlockConditions
        };
    }

    public static BuffEntryDto Apply(BuffEntryDto buff, bool zh) => new()
    {
        Id = buff.Id,
        Name = Name(zh),
        IsMasked = true,
        IsLocked = true,
        UnlockConditions = buff.UnlockConditions
    };

    public static CombatEnemyDto Apply(CombatEnemyDto enemy, bool zh) => new()
    {
        Id = enemy.Id,
        Name = Name(zh),
        IsMasked = true,
        IsLocked = true,
        UnlockConditions = enemy.UnlockConditions
    };
}
