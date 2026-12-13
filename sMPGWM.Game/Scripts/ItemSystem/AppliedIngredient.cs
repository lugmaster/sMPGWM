using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record AppliedIngredient
{
    public IngredientItemDefinition Ingredient { get; }
    public IngredientQualityDefinition Quality { get; }
    public IReadOnlyList<EquipmentModifierDefinition> Modifiers { get; }

    public AppliedIngredient(IngredientItemDefinition ingredient, IngredientQualityDefinition quality,
        IReadOnlyList<EquipmentModifierDefinition> modifiers)
    {
        Ingredient = ingredient;
        Quality = quality;
        var choices = new EquipmentModifierDefinition[modifiers.Count];
        for (var i = 0; i < choices.Length; i++) choices[i] = modifiers[i];
        Modifiers = Array.AsReadOnly(choices);
    }

    public bool Equals(AppliedIngredient? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other == null || Ingredient != other.Ingredient || Quality != other.Quality ||
            Modifiers.Count != other.Modifiers.Count) return false;
        for (var i = 0; i < Modifiers.Count; i++)
            if (Modifiers[i] != other.Modifiers[i]) return false;
        return true;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Ingredient);
        hash.Add(Quality);
        for (var i = 0; i < Modifiers.Count; i++) hash.Add(Modifiers[i]);
        return hash.ToHashCode();
    }
}
