using System.ComponentModel;
using System.Runtime.InteropServices;

namespace CueForge.Services;

/// <summary>Guarda segredos no Gerenciador de Credenciais do Windows, nunca no settings.json.</summary>
public sealed class SecureApiKeyStore
{
    private const string AudDTarget = "TagForge/AudD";
    private const string NvidiaNimTarget = "TagForge/NvidiaNim";
    private const string DiscogsTarget = "TagForge/Discogs";
    private const string AcoustIdTarget = "TagForge/AcoustID";
    private const string LegacySoundCloudTarget = "TagForge/SoundCloud";
    private const string LegacyOpenAiTarget = "TagForge/OpenAI";
    private const uint GenericCredential = 1;
    private const uint PersistLocalMachine = 2;
    private const int NotFound = 1168;

    public string LoadAudDKey() => Read(AudDTarget);
    public void SaveAudDKey(string value) => Save(AudDTarget, value);
    public void DeleteAudDKey() => Delete(AudDTarget);
    public string LoadNvidiaNimKey() => Read(NvidiaNimTarget);
    public void SaveNvidiaNimKey(string value) => Save(NvidiaNimTarget, value);
    public void DeleteNvidiaNimKey() => Delete(NvidiaNimTarget);
    public string LoadDiscogsToken() => Read(DiscogsTarget);
    public void SaveDiscogsToken(string value) => Save(DiscogsTarget, value);
    public void DeleteDiscogsToken() => Delete(DiscogsTarget);
    public string LoadAcoustIdKey() => Read(AcoustIdTarget);
    public void SaveAcoustIdKey(string value) => Save(AcoustIdTarget, value);
    public void DeleteAcoustIdKey() => Delete(AcoustIdTarget);
    public void DeleteLegacySoundCloudToken() => Delete(LegacySoundCloudTarget);


    public void DeleteLegacyOpenAiKey() => Delete(LegacyOpenAiTarget);

    private static void Save(string target, string value)
    {
        var secret = (value ?? "").Trim();
        if (secret.Length == 0) { Delete(target); return; }
        var secretPointer = Marshal.StringToCoTaskMemUni(secret);
        try
        {
            var credential = new NativeCredential
            {
                Type = GenericCredential, TargetName = target,
                CredentialBlobSize = (uint)(secret.Length * sizeof(char)), CredentialBlob = secretPointer,
                Persist = PersistLocalMachine, UserName = Environment.UserName
            };
            if (!CredWrite(ref credential, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(secretPointer); }
    }

    private static void Delete(string target)
    {
        if (CredDelete(target, GenericCredential, 0)) return;
        var error = Marshal.GetLastWin32Error();
        if (error != NotFound) throw new Win32Exception(error);
    }

    private static string Read(string target)
    {
        if (!CredRead(target, GenericCredential, 0, out var credentialPointer))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == NotFound) return "";
            throw new Win32Exception(error);
        }

        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(credentialPointer);
            if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0) return "";
            return Marshal.PtrToStringUni(credential.CredentialBlob, checked((int)credential.CredentialBlobSize / sizeof(char))) ?? "";
        }
        finally
        {
            CredFree(credentialPointer);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);
}
