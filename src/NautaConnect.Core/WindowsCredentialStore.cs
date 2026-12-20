using System;
using System.Runtime.InteropServices;
using System.Text;

namespace NautaConnect.Core;

/// <summary>
/// Stores the Nauta password in Windows Credential Manager (generic credential,
/// encrypted by Windows for the current user). The password never goes to the
/// registry, to a file, or to a log.
/// </summary>
public static class WindowsCredentialStore
{
    private const string TargetPrefix = "NautaConnectPlus:";
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int MaxBlobBytes = 2560; // CRED_MAX_CREDENTIAL_BLOB_SIZE

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);

    public static bool SavePassword(string account, string password)
    {
        byte[] blob = Encoding.Unicode.GetBytes(password);
        if (account.Length == 0 || blob.Length == 0 || blob.Length > MaxBlobBytes)
        {
            return false;
        }

        IntPtr target = Marshal.StringToCoTaskMemUni(TargetPrefix + account);
        IntPtr userName = Marshal.StringToCoTaskMemUni(account);
        IntPtr blobPointer = Marshal.AllocCoTaskMem(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, blobPointer, blob.Length);
            var credential = new NativeCredential
            {
                Type = CredTypeGeneric,
                TargetName = target,
                UserName = userName,
                CredentialBlob = blobPointer,
                CredentialBlobSize = (uint)blob.Length,
                Persist = CredPersistLocalMachine,
            };
            return CredWrite(ref credential, 0);
        }
        finally
        {
            // Wipe the unmanaged copy of the password before releasing it.
            Marshal.Copy(new byte[blob.Length], 0, blobPointer, blob.Length);
            Marshal.FreeCoTaskMem(blobPointer);
            Marshal.FreeCoTaskMem(userName);
            Marshal.FreeCoTaskMem(target);
            Array.Clear(blob, 0, blob.Length);
        }
    }

    public static string? LoadPassword(string account)
    {
        if (account.Length == 0 || !CredRead(TargetPrefix + account, CredTypeGeneric, 0, out IntPtr pointer))
        {
            return null;
        }

        try
        {
            NativeCredential credential = Marshal.PtrToStructure<NativeCredential>(pointer);
            if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0)
            {
                return null;
            }
            // The blob is UTF-16 without a terminator; the size is in bytes.
            return Marshal.PtrToStringUni(credential.CredentialBlob, (int)credential.CredentialBlobSize / 2);
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public static bool DeletePassword(string account) =>
        account.Length > 0 && CredDelete(TargetPrefix + account, CredTypeGeneric, 0);
}
