using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Options;

namespace Freight.Api.Modules.Notifications;

public enum PushResult { Ok, InvalidToken }

public interface IPushSender
{
    /// <summary>Returns InvalidToken when the device token is no longer valid (it should be deleted); throws on other failures.</summary>
    Task<PushResult> SendAsync(string deviceToken, string title, string body, IReadOnlyDictionary<string, string> data);
}

public class FcmOptions
{
    /// <summary>Firebase service-account JSON (store in Key Vault, not in appsettings).</summary>
    public string? CredentialsJson { get; set; }
}

/// <summary>Firebase Cloud Messaging, used by the Capacitor app on Android (and iOS via APNs through FCM).</summary>
public class FcmPushSender : IPushSender
{
    private readonly FirebaseMessaging _messaging;

    public FcmPushSender(IOptions<FcmOptions> options)
    {
        var credential = CredentialFactory.FromJson<ServiceAccountCredential>(options.Value.CredentialsJson).ToGoogleCredential();
        var app = FirebaseApp.GetInstance("freight") ?? FirebaseApp.Create(new AppOptions { Credential = credential }, "freight");
        _messaging = FirebaseMessaging.GetMessaging(app);
    }

    public async Task<PushResult> SendAsync(string deviceToken, string title, string body, IReadOnlyDictionary<string, string> data)
    {
        try
        {
            await _messaging.SendAsync(new Message
            {
                // The Capacitor push plugin hands us an FCM registration token, which is what Token takes.
#pragma warning disable CS0618
                Token = deviceToken,
#pragma warning restore CS0618
                Notification = new Notification { Title = title, Body = body },
                Data = data,
                Android = new AndroidConfig { Priority = Priority.High },
            });
            return PushResult.Ok;
        }
        catch (FirebaseMessagingException ex) when (ex.MessagingErrorCode is MessagingErrorCode.Unregistered or MessagingErrorCode.InvalidArgument)
        {
            return PushResult.InvalidToken;
        }
    }
}

/// <summary>Development fallback when FCM isn't configured.</summary>
public class LoggingPushSender(ILogger<LoggingPushSender> log) : IPushSender
{
    public Task<PushResult> SendAsync(string deviceToken, string title, string body, IReadOnlyDictionary<string, string> data)
    {
        log.LogInformation("Push (not sent, FCM not configured) to {Token}: {Title} — {Body}", deviceToken, title, body);
        return Task.FromResult(PushResult.Ok);
    }
}
