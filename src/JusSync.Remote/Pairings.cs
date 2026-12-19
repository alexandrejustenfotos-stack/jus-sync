using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;

namespace JusSync.Remote;

public sealed record InvitationInfo(string Address, string Link, string Pin, DateTimeOffset Expires);
public sealed record PhoneInfo(string Id, string Name, string Ip, DateTimeOffset Expires, bool Connected);

internal sealed record PairRequest(string? Session, string? Token, string? Pin, string? Name);
internal sealed class Pairings(TimeProvider time)
{
    private readonly object gate = new();
    private Invite? invite;
    private readonly Dictionary<string, Phone> phones = new(StringComparer.Ordinal);

    public InvitationInfo NewInvite(string address)
    {
        lock (gate)
        {
            string id = RandomToken(12);
            string token = RandomToken(24);
            string pin = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
            DateTimeOffset expires = time.GetUtcNow().AddMinutes(5);
            invite = new(id, Hash(token), Hash(pin), expires);
            return new(address, $"{address}/#sid={id}&token={token}&exp={expires.ToUnixTimeSeconds()}", pin, expires);
        }
    }

    public Phone? Pair(PairRequest request, IPAddress remote)
    {
        lock (gate)
        {
            Prune();
            if (invite == null || invite.Attempts >= 8 || request.Session != invite.Id ||
                request.Token?.Length != 32 ||
                !CryptographicOperations.FixedTimeEquals(invite.TokenHash, Hash(request.Token)))
                return null;
            invite.Attempts++;
            if (request.Pin?.Length != 6 || !CryptographicOperations.FixedTimeEquals(invite.PinHash, Hash(request.Pin)))
                return null;
            if (phones.Count >= 4) return null;

            string name = string.IsNullOrWhiteSpace(request.Name) ? "Celular" : request.Name.Trim();
            name = string.Concat(name.Where(c => !char.IsControl(c)).Take(32));
            var phone = new Phone(RandomToken(32), RandomToken(12), name, remote.ToString(), time.GetUtcNow().AddHours(2));
            invite = null;
            phones.Add(phone.Secret, phone);
            return phone;
        }
    }

    public Phone? Authenticate(string? secret, IPAddress ip)
    {
        if (secret?.Length != 43) return null;
        lock (gate)
        {
            Prune();
            return phones.TryGetValue(secret, out var phone) && phone.Ip == ip.ToString() ? phone : null;
        }
    }

    public PhoneInfo[] Snapshot()
    {
        lock (gate)
        {
            Prune();
            long recent = time.GetUtcNow().AddSeconds(-4).UtcTicks;
            return phones.Values.Select(p => new PhoneInfo(p.Id, p.Name, p.Ip, p.Expires,
                Volatile.Read(ref p.Connections) > 0 || Volatile.Read(ref p.LastPoll) >= recent)).ToArray();
        }
    }

    public void MarkPolling(Phone phone) => Interlocked.Exchange(ref phone.LastPoll, time.GetUtcNow().UtcTicks);

    public void Revoke(string id)
    {
        lock (gate)
        {
            var phone = phones.Values.FirstOrDefault(p => p.Id == id);
            if (phone != null) Remove(phone);
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            invite = null;
            foreach (var phone in phones.Values.ToArray()) Remove(phone);
        }
    }

    private void Prune()
    {
        DateTimeOffset now = time.GetUtcNow();
        if (invite?.Expires <= now) invite = null;
        foreach (var phone in phones.Values.Where(p => p.Expires <= now).ToArray()) Remove(phone);
    }

    private void Remove(Phone phone)
    {
        phones.Remove(phone.Secret);
        phone.Revoked.Cancel();
    }

    private static string RandomToken(int count) => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(count));
    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));

    private sealed record Invite(string Id, byte[] TokenHash, byte[] PinHash, DateTimeOffset Expires)
    {
        public int Attempts { get; set; }
    }

    internal sealed record Phone([property: JsonIgnore] string Secret, string Id, string Name, string Ip, DateTimeOffset Expires)
    {
        public readonly CancellationTokenSource Revoked = new();
        public int Connections;
        public long LastPoll;
        private long commandSecond;
        private int commands;
        private readonly object commandGate = new();

        public bool AcceptCommand()
        {
            lock (commandGate)
            {
                long second = Environment.TickCount64 / 1000;
                if (second != commandSecond) { commandSecond = second; commands = 0; }
                return ++commands <= 40;
            }
        }
    }
}
