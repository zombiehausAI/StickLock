using StickLock.Models;

namespace StickLock.Tests;

public class BindingFamilyTests {
    [Theory]
    [InlineData("Flight Movement", "flight")]
    [InlineData("Flight General", "flight")]
    [InlineData("Flight View & Camera", "flight")]
    [InlineData("Spaceship Docking", "flight")]
    [InlineData("Quantum Travel", "flight")]
    [InlineData("Flight Weapons", "weapons")]
    [InlineData("Flight Missiles", "weapons")]
    [InlineData("Turret Advanced", "weapons")]
    [InlineData("Turret Movement", "weapons")]
    [InlineData("Spaceship Auto Weapons", "weapons")]
    [InlineData("Flight Targeting", "targeting")]
    [InlineData("Spaceship Targeting Advanced", "targeting")]
    [InlineData("Spaceship Scanning", "targeting")]
    [InlineData("Radar & Ping", "targeting")]
    [InlineData("Spaceship Target Hailing", "targeting")]
    [InlineData("Power & Shields", "power")]
    [InlineData("Spaceship Defensive", "power")]
    [InlineData("Cockpit & Seat", "cockpit")]
    [InlineData("Vehicle Mfd", "cockpit")]
    [InlineData("Lights Controller", "cockpit")]
    [InlineData("Spaceship Hud", "cockpit")]
    [InlineData("Mapui", "cockpit")]
    [InlineData("Mining & Salvage", "utility")]
    [InlineData("Spaceship Salvage", "utility")]
    [InlineData("Tractor Beam", "utility")]
    [InlineData("Mining", "utility")]
    [InlineData("Player", "onfoot")]
    [InlineData("Ground Vehicles: Driving", "onfoot")]
    [InlineData("Zero Gravity Traversal", "onfoot")]
    [InlineData("Default", "other")]
    [InlineData("Server Renderer", "other")]
    [InlineData("", "other")]
    [InlineData(null, "other")]
    public void Classify_GroupsRealStarCitizenCategories(string? category, string expected) {
        Assert.Equal(expected, BindingFamilies.Classify(category).Key);
    }

    [Fact]
    public void Families_HaveUniqueKeysAndColors() {
        Assert.Equal(BindingFamilies.All.Count, BindingFamilies.All.Select(f => f.Key).Distinct().Count());
        Assert.Equal(BindingFamilies.All.Count, BindingFamilies.All.Select(f => f.Color).Distinct().Count());
    }

    [Theory]
    [InlineData("Toggle Mining Mode", "Mining Mode")]
    [InlineData("Set Guns Mode", "Guns Mode")]
    [InlineData("Weapon Preset Fire Guns0", "Preset…Guns0")]
    [InlineData("Weapon Preset Fire Guns2", "Preset…Guns2")]
    [InlineData("Engineering Assignment Shields Increase", "Shields Increase")]
    [InlineData("Engineering Assignment Weapons Decrease", "Weapons Decrease")]
    [InlineData("Tractor Beam Vehicle Increase Distance", "Vehicle…Distance")]
    [InlineData("Master Mode Cycle Long", "Master…Long")]
    [InlineData("Light Amplification Toggle", "Light…Toggle")]
    [InlineData("Fire", "Fire")]
    [InlineData("Toggle", "Toggle")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void ShortActionLabel_DropsFillerAndKeepsTheDistinguishingEnd(string? input, string expected) {
        Assert.Equal(expected, BindingFamilies.ShortActionLabel(input));
    }

    [Fact]
    public void ShortActionLabel_TwoWordLongLabelIsCutWithEllipsis() {
        // Only two words, so there is no middle to elide: it is cut and marked with an ellipsis.
        var label = BindingFamilies.ShortActionLabel("Supercalifragilisticexpialidocious Mode", 16);
        Assert.True(label.Length <= 16);
        Assert.EndsWith("…", label);
        Assert.StartsWith("Supercali", label);
    }

    [Fact]
    public void ShortActionLabel_NeverExceedsLimit() {
        foreach (var s in new[] { "Spaceship Targeting Advanced Lock", "Supercalifragilisticexpialidocious", "Master Mode Cycle Long" }) {
            Assert.True(BindingFamilies.ShortActionLabel(s, 13).Length <= 13, s);
        }
    }
}
