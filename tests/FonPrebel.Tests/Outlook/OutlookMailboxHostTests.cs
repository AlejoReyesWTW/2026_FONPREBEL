using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.30 r3 y r5 (S78/T26): con la ventana de Edge en un host de Outlook web y sin pantalla de ingreso, la
/// sesión está activa aunque el DOM real de la bandeja no coincida con los marcadores. Un host de ingreso de
/// Microsoft o un host parecido no cuentan.
/// </summary>
public sealed class OutlookMailboxHostTests
{
    [Theory]
    [InlineData("https://outlook.office.com/mail/")]
    [InlineData("https://outlook.office.com/mail/inbox?culture=es-CO")]
    [InlineData("https://outlook.office365.com/owa/")]
    [InlineData("https://outlook.cloud.microsoft/mail/")]
    [InlineData("https://outlook.live.com/mail/0/")]
    [InlineData("https://sub.outlook.office.com/mail/")]
    [InlineData("https://OUTLOOK.OFFICE.COM/mail/")]
    public void Outlook_web_hosts_count_as_a_mailbox_host(string url) =>
        Assert.True(OutlookScreenMarkers.IsMailboxHost(url));

    [Theory]
    [InlineData("https://login.microsoftonline.com/common/resume?username=persona%40ejemplo.test")]
    [InlineData("https://login.microsoftonline.com/common/login")]
    [InlineData("https://login.microsoft.com/common/fido/get?uiflavor=Web")]
    [InlineData("https://outlook.office.com.evil.example/mail")]
    [InlineData("https://notoutlook.office.com/mail")]
    [InlineData("https://outlook.office.com@evil.example/mail")]
    [InlineData("https://outlook.office.microsoft.com/mail")]
    [InlineData("http://")]
    [InlineData("about:blank")]
    [InlineData("/mail/")]
    [InlineData("")]
    [InlineData(null)]
    public void Login_hosts_lookalikes_and_non_urls_are_not_mailbox_hosts(string? url) =>
        Assert.False(OutlookScreenMarkers.IsMailboxHost(url));
}
