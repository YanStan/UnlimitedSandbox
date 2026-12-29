using UnityEngine;
public static class UnlimitedVariantSurface
{
    public static Material Create(Material source, Color tint)
    {
        return Create(source, tint.r > .8f ? 1 : tint.b > .8f ? 2 : 3);
    }

    public static Material Create(Material source, int variant)
    {
        if (!source || !source.HasProperty("_UnlimitedHueVariant")) return null;
        if (variant==4 && source.shader.name!="Unlimited/Mobs/ProceduralMossyStone") return null;
        var material = new Material(source) { name = source.name + " (species palette)" };
        material.SetFloat("_UnlimitedHueVariant", variant);
        return material;
    }
}
