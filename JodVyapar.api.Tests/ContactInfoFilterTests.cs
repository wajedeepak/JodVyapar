using JodVyapar.Api.Common.Text;

namespace JodVyapar.Api.Tests;

public sealed class ContactInfoFilterTests
{
    [Theory]
    [InlineData("Call 9876543210")]
    [InlineData("Call 98765 43210")]
    [InlineData("Call 98765-43210")]
    [InlineData("WhatsApp +91 98765 43210")]
    [InlineData("+91-9876543210 any time")]
    [InlineData("Landline 022 2345 6789")]
    [InlineData("09876543210")]
    public void PhoneNumbers_AreRejected(string text) =>
        Assert.True(ContactInfoFilter.ContainsContactInfo(text));

    [Theory]
    [InlineData("Mail sales@patel.co.in")]
    [InlineData("asha.p+orders@gmail.com")]
    public void EmailAddresses_AreRejected(string text) =>
        Assert.True(ContactInfoFilter.ContainsContactInfo(text));

    [Theory]
    [InlineData("See https://example.org/catalogue")]
    [InlineData("Visit www.patelfabrics.in")]
    [InlineData("Order on patelfabrics.com")]
    public void WebAddresses_AreRejected(string text) =>
        Assert.True(ContactInfoFilter.ContainsContactInfo(text));

    [Theory]
    [InlineData("Supplied by Patel Textiles Pvt Ltd")]
    [InlineData("patel textiles quality")]
    [InlineData("PATEL-TEXTILES grade A")]
    public void OwnCompanyName_IsRejected(string text) =>
        Assert.True(ContactInfoFilter.ContainsContactInfo(text, "Patel Textiles Pvt Ltd"));

    [Theory]
    [InlineData("50 kg 200 mesh")]
    [InlineData("Size 1.5 mm, 40s count, 3-ply")]
    [InlineData("HSN 5205 grade A, GSM 180")]
    [InlineData("Order 2,000 pcs by 15-12-2026")]
    [InlineData("Price ₹1,250.50 per kg")]
    [InlineData("Combed cotton yarn for textiles")]
    [InlineData("")]
    [InlineData(null)]
    public void OrdinaryProductText_IsAllowed(string? text) =>
        Assert.False(ContactInfoFilter.ContainsContactInfo(text, "Patel Textiles Pvt Ltd"));

    [Fact]
    public void OneWordCompanyCore_DoesNotBlockCommonWords() =>
        Assert.False(ContactInfoFilter.ContainsContactInfo("Pure cotton yarn", "Cotton Co"));

    [Fact]
    public void FirstOffendingField_NamesTheField() =>
        Assert.Equal("note", ContactInfoFilter.FirstOffendingField(null, ("quality", "Grade A"), ("note", "ring 98765 43210")));
}
