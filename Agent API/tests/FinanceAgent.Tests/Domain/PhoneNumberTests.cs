using FinanceAgent.Domain.Messaging;

namespace FinanceAgent.Tests.Domain;

public class PhoneNumberTests
{
    [Theory]
    [InlineData("5547999999999", "5547999999999")]
    [InlineData("+55 (47) 99999-9999", "5547999999999")]
    [InlineData(" 5547999999999 ", "5547999999999")]
    [InlineData("5547999999999@s.whatsapp.net", "5547999999999")]
    [InlineData("5547999999999:12@s.whatsapp.net", "5547999999999")]
    [InlineData("5547999999999@c.us", "5547999999999")]
    public void Phone_numbers_and_phone_jids_become_digits(string input, string expected) =>
        Assert.Equal(expected, PhoneNumber.TryNormalize(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("80401955573785@lid")]     // LID: a number, but NOT the user's phone
    [InlineData("120363025246125486@g.us")] // group
    [InlineData("reset-user")]
    [InlineData("1234567")]                // too short
    [InlineData("1234567890123456")]       // too long
    [InlineData("0047999999999")]          // leading zero (trunk prefix, not international)
    [InlineData("55479999abc")]
    public void Anything_else_is_not_a_phone(string? input) =>
        Assert.Null(PhoneNumber.TryNormalize(input));
}
