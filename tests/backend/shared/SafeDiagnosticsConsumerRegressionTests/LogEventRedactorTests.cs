using Intelibill.Shared.Web.Logging;
using Serilog.Events;
using Serilog.Parsing;

namespace Intelibill.SafeDiagnosticsConsumerRegressionTests;

public sealed class LogEventRedactorTests
{
    private static LogEventRedactor CreateSut(bool maskPersonalData = false) => new(maskPersonalData);

    [Theory]
    [InlineData("authorization")]
    [InlineData("ProxyAuthorization")]
    [InlineData("cookie")]
    [InlineData("Set-Cookie")]
    [InlineData("QueryString")]
    [InlineData("code")]
    [InlineData("VerificationCode")]
    [InlineData("confirmation_code")]
    [InlineData("otp")]
    [InlineData("OtpCode")]
    [InlineData("PIN")]
    [InlineData("totp_code")]
    [InlineData("recovery-code")]
    [InlineData("RecoveryCodes")]
    [InlineData("token")]
    [InlineData("AccessToken")]
    [InlineData("refresh_token")]
    [InlineData("IdToken")]
    [InlineData("raw-token")]
    [InlineData("Bearer")]
    [InlineData("Password")]
    [InlineData("secret")]
    [InlineData("ClientSecret")]
    [InlineData("api_key")]
    [InlineData("X-Api-Key")]
    [InlineData("PrivateKey")]
    [InlineData("Signature")]
    [InlineData("ConnectionString")]
    [InlineData("Credential")]
    [InlineData("Credentials")]
    [InlineData("Link")]
    [InlineData("ResetLink")]
    public void IsCredentialName_MatchesAllExactCredentialNamesRegardlessOfCaseOrSeparators(string name)
    {
        Assert.True(LogEventRedactor.IsCredentialName(name));
    }

    [Theory]
    [InlineData("UserPassword")]
    [InlineData("db_password")]
    [InlineData("session-token")]
    [InlineData("SigningSecret")]
    [InlineData("ExternalApiKey")]
    [InlineData("rsa_private_key")]
    [InlineData("MerchantConnectionString")]
    [InlineData("SessionCookie")]
    [InlineData("InviteLink")]
    [InlineData("SmsOtp")]
    [InlineData("ServiceCredential")]
    [InlineData("AwsCredentials")]
    public void IsCredentialName_MatchesCredentialSuffixesRegardlessOfCaseOrSeparators(string name)
    {
        Assert.True(LogEventRedactor.IsCredentialName(name));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    [InlineData("___")]
    [InlineData("---")]
    [InlineData("StatusCode")]
    [InlineData("ErrorCode")]
    [InlineData("HsnCode")]
    [InlineData("Barcode")]
    [InlineData("Pincode")]
    [InlineData("SalesPrice")]
    [InlineData("TaxRatePercent")]
    [InlineData("DocumentNumber")]
    [InlineData("ShopId")]
    [InlineData("TraceId")]
    [InlineData("Email")]
    [InlineData("PhoneNumber")]
    [InlineData("Pan")]
    public void IsCredentialName_ReturnsFalseForBlankPunctuationOrNonCredentialNames(string? name)
    {
        Assert.False(LogEventRedactor.IsCredentialName(name));
    }

    [Fact]
    public void IsCredentialName_HandlesNamesLongerThanStackBuffer()
    {
        var prefix = new string('a', 140);

        Assert.True(LogEventRedactor.IsCredentialName($"{prefix}Token"));
        Assert.False(LogEventRedactor.IsCredentialName($"{prefix}Amount"));
    }

    [Theory]
    [InlineData("email")]
    [InlineData("EMAIL")]
    [InlineData("phone")]
    [InlineData("PhoneNumber")]
    [InlineData("phone_number")]
    [InlineData("Mobile")]
    [InlineData("CardNumber")]
    [InlineData("card-number")]
    [InlineData("Aadhaar")]
    [InlineData("PAN")]
    [InlineData("CustomerEmail")]
    [InlineData("billing_email_address")]
    [InlineData("ContactPhone")]
    [InlineData("SupportPhoneNumber")]
    public void IsPersonalDataName_MatchesPersonalNamesAndSuffixesRegardlessOfCaseOrSeparators(string name)
    {
        Assert.True(LogEventRedactor.IsPersonalDataName(name));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("___")]
    [InlineData("Name")]
    [InlineData("Address")]
    [InlineData("SpanId")]
    [InlineData("TimeSpan")]
    [InlineData("CompanyPan")]
    [InlineData("Password")]
    [InlineData("AccessToken")]
    [InlineData("SalesPrice")]
    public void IsPersonalDataName_ReturnsFalseForBlankPunctuationOrNonPersonalNames(string? name)
    {
        Assert.False(LogEventRedactor.IsPersonalDataName(name));
    }

    [Fact]
    public void IsPersonalDataName_HandlesNamesLongerThanStackBuffer()
    {
        var prefix = new string('a', 140);

        Assert.True(LogEventRedactor.IsPersonalDataName($"{prefix}Email"));
        Assert.False(LogEventRedactor.IsPersonalDataName($"{prefix}Amount"));
    }

    [Fact]
    public void Redact_MasksCredentialsAlwaysAndPersonalDataOnlyWhenEnabled()
    {
        var raw = CreateEvent(
            new LogEventProperty("UserPassword", new ScalarValue("pw-secret")),
            new LogEventProperty("X-Api-Key", new ScalarValue("api-secret")),
            new LogEventProperty("StatusCode", new ScalarValue(200)),
            new LogEventProperty("CustomerEmail", new ScalarValue("owner@shop.test")),
            new LogEventProperty("Pan", new ScalarValue("ABCDE1234F")),
            new LogEventProperty("SpanId", new ScalarValue("span-visible")));

        var withoutPiiMasking = CreateSut(maskPersonalData: false).Redact(raw);
        var withPiiMasking = CreateSut(maskPersonalData: true).Redact(raw);

        Assert.Equal(LogEventRedactor.Masked, Scalar(withoutPiiMasking, "UserPassword"));
        Assert.Equal(LogEventRedactor.Masked, Scalar(withoutPiiMasking, "X-Api-Key"));
        Assert.Equal(200, Scalar(withoutPiiMasking, "StatusCode"));
        Assert.Equal("owner@shop.test", Scalar(withoutPiiMasking, "CustomerEmail"));
        Assert.Equal("ABCDE1234F", Scalar(withoutPiiMasking, "Pan"));
        Assert.Equal("span-visible", Scalar(withoutPiiMasking, "SpanId"));

        Assert.Equal(LogEventRedactor.Masked, Scalar(withPiiMasking, "UserPassword"));
        Assert.Equal(LogEventRedactor.Masked, Scalar(withPiiMasking, "X-Api-Key"));
        Assert.Equal(200, Scalar(withPiiMasking, "StatusCode"));
        Assert.Equal(LogEventRedactor.Masked, Scalar(withPiiMasking, "CustomerEmail"));
        Assert.Equal(LogEventRedactor.Masked, Scalar(withPiiMasking, "Pan"));
        Assert.Equal("span-visible", Scalar(withPiiMasking, "SpanId"));
    }

    [Fact]
    public void Redact_MasksNestedStructureDictionaryAndPairBySameNameRules()
    {
        var raw = CreateEvent(
            new LogEventProperty(
                "Nested",
                new StructureValue(
                [
                    new LogEventProperty("SigningSecret", new ScalarValue("nested-secret")),
                    new LogEventProperty("ErrorCode", new ScalarValue("Item.NotFound")),
                ])),
            new LogEventProperty(
                "Headers",
                new DictionaryValue(
                [
                    new KeyValuePair<ScalarValue, LogEventPropertyValue>(
                        new ScalarValue("refresh-token"),
                        new ScalarValue("refresh-secret")),
                    new KeyValuePair<ScalarValue, LogEventPropertyValue>(
                        new ScalarValue("X-Shop"),
                        new ScalarValue("shop-1")),
                ])),
            new LogEventProperty("Pair", new ScalarValue("[Authorization, Bearer secret-value]")));

        var redacted = CreateSut(maskPersonalData: false).Redact(raw);

        var nested = Assert.IsType<StructureValue>(redacted.Properties["Nested"])
            .Properties
            .ToDictionary(p => p.Name, p => Assert.IsType<ScalarValue>(p.Value).Value);
        var headers = Assert.IsType<DictionaryValue>(redacted.Properties["Headers"]).Elements;

        Assert.Equal(LogEventRedactor.Masked, nested["SigningSecret"]);
        Assert.Equal("Item.NotFound", nested["ErrorCode"]);
        Assert.Equal(LogEventRedactor.Masked, Assert.IsType<ScalarValue>(headers[new ScalarValue("refresh-token")]).Value);
        Assert.Equal("shop-1", Assert.IsType<ScalarValue>(headers[new ScalarValue("X-Shop")]).Value);
        Assert.Equal($"[Authorization, {LogEventRedactor.Masked}]", Scalar(redacted, "Pair"));
    }

    private static LogEvent CreateEvent(params LogEventProperty[] properties) => new(
        DateTimeOffset.UtcNow,
        LogEventLevel.Information,
        exception: null,
        new MessageTemplateParser().Parse("Test event"),
        properties);

    private static object? Scalar(LogEvent logEvent, string name) =>
        Assert.IsType<ScalarValue>(logEvent.Properties[name]).Value;
}
