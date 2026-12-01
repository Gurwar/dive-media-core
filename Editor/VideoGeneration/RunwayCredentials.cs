using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Dive.MediaCore.Video
{
    /// <summary>Per-Windows-user secret storage. No credentials are serialized into Unity assets.</summary>
    public static class RunwayCredentials
    {
        const string Target = "VideoDecoder.VideoLab.Runway";
        const uint Generic = 1, LocalMachine = 2;
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Credential
        {
            public uint Flags, Type;
            public string TargetName, Comment;
            public long LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist, AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias, UserName;
        }
        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool Write(ref Credential credential, uint flags);
        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool Read(string target, uint type, uint flags, out IntPtr credential);
        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool Delete(string target, uint type, uint flags);
        [DllImport("advapi32.dll")] static extern void CredFree(IntPtr credential);
        static void CheckPlatform()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                throw new PlatformNotSupportedException("Saved keys use Windows Credential Manager. Use RUNWAYML_API_SECRET on other systems.");
        }
        public static void Save(string key)
        {
            CheckPlatform();
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Enter a Runway API key before saving.");
            byte[] bytes = Encoding.Unicode.GetBytes(key.Trim());
            IntPtr blob = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, blob, bytes.Length);
                var credential = new Credential { Type = Generic, TargetName = Target, CredentialBlobSize = (uint)bytes.Length,
                    CredentialBlob = blob, Persist = LocalMachine, UserName = "Runway API" };
                if (!Write(ref credential, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally
            {
                for (int i = 0; i < bytes.Length; i++) Marshal.WriteByte(blob, i, 0);
                Marshal.FreeHGlobal(blob); Array.Clear(bytes, 0, bytes.Length);
            }
        }
        public static string Load()
        {
            CheckPlatform();
            IntPtr pointer;
            if (!Read(Target, Generic, 0, out pointer))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == 1168) return "";
                throw new Win32Exception(error);
            }
            try
            {
                var credential = (Credential)Marshal.PtrToStructure(pointer, typeof(Credential));
                return Marshal.PtrToStringUni(credential.CredentialBlob, (int)credential.CredentialBlobSize / 2) ?? "";
            }
            finally { CredFree(pointer); }
        }
        public static void Remove()
        {
            CheckPlatform();
            if (!Delete(Target, Generic, 0) && Marshal.GetLastWin32Error() != 1168)
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }
}
