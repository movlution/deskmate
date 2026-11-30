using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Deskmate
{
    // Authenticode check: signed by a trusted chain, and who signed it
    static class Signature
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WinTrustFile
        {
            public int cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile, pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct TrustData
        {
            public int cbStruct;
            public IntPtr pPolicyCallbackData, pSIPClientData;
            public int dwUIChoice, fdwRevocationChecks, dwUnionChoice;
            public IntPtr pFile;
            public int dwStateAction;
            public IntPtr hWVTStateData, pwszURLReference;
            public int dwProvFlags, dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref TrustData data);

        const int CERT_QUERY_OBJECT_FILE = 1;
        const int CERT_QUERY_CONTENT_FLAG_PKCS7_SIGNED_EMBED = 1 << 10;
        const int CERT_QUERY_FORMAT_FLAG_BINARY = 1 << 1;
        const int CMSG_SIGNER_CERT_INFO_PARAM = 7;
        const uint CERT_FIND_SUBJECT_CERT = 0x000B0000;
        const uint X509_ASN_OR_PKCS7 = 0x00010001;

        [StructLayout(LayoutKind.Sequential)]
        struct CERT_CONTEXT
        {
            public uint dwCertEncodingType;
            public IntPtr pbCertEncoded;
            public int cbCertEncoded;
            public IntPtr pCertInfo;
            public IntPtr hCertStore;
        }

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CryptQueryObject(int dwObjectType, string pvObject, int dwExpectedContentTypeFlags, int dwExpectedFormatTypeFlags, int dwFlags,
            out int pdwMsgAndCertEncodingType, out int pdwContentType, out int pdwFormatType, out IntPtr phCertStore, out IntPtr phMsg, IntPtr ppvContext);
        [DllImport("crypt32.dll", SetLastError = true)]
        static extern bool CryptMsgGetParam(IntPtr hCryptMsg, int dwParamType, int dwIndex, IntPtr pvData, ref int pcbData);
        [DllImport("crypt32.dll", SetLastError = true)]
        static extern IntPtr CertFindCertificateInStore(IntPtr hCertStore, uint dwCertEncodingType, uint dwFindFlags, uint dwFindType, IntPtr pvFindPara, IntPtr pPrevCertContext);
        [DllImport("crypt32.dll")] static extern bool CertFreeCertificateContext(IntPtr pCertContext);
        [DllImport("crypt32.dll")] static extern bool CertCloseStore(IntPtr hCertStore, int dwFlags);
        [DllImport("crypt32.dll")] static extern bool CryptMsgClose(IntPtr hCryptMsg);

        static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        // Verified Authenticode signer certificate using non-obsolete .NET 10 loader API, else null
        internal static X509Certificate2 LoadSignedCertificate(string path)
        {
            if (string.IsNullOrEmpty(path) || !Trusted(path)) return null;
            IntPtr store = IntPtr.Zero, msg = IntPtr.Zero;
            IntPtr pCertInfo = IntPtr.Zero, pCertCtx = IntPtr.Zero;
            try
            {
                int enc, content, fmt;
                if (!CryptQueryObject(CERT_QUERY_OBJECT_FILE, path, CERT_QUERY_CONTENT_FLAG_PKCS7_SIGNED_EMBED,
                    CERT_QUERY_FORMAT_FLAG_BINARY, 0, out enc, out content, out fmt, out store, out msg, IntPtr.Zero))
                    return null;
                if (store == IntPtr.Zero || msg == IntPtr.Zero) return null;
                int cb = 0;
                if (!CryptMsgGetParam(msg, CMSG_SIGNER_CERT_INFO_PARAM, 0, IntPtr.Zero, ref cb) || cb <= 0) return null;
                pCertInfo = Marshal.AllocHGlobal(cb);
                if (!CryptMsgGetParam(msg, CMSG_SIGNER_CERT_INFO_PARAM, 0, pCertInfo, ref cb)) return null;
                pCertCtx = CertFindCertificateInStore(store, X509_ASN_OR_PKCS7, 0, CERT_FIND_SUBJECT_CERT, pCertInfo, IntPtr.Zero);
                if (pCertCtx == IntPtr.Zero) return null;
                var cc = Marshal.PtrToStructure<CERT_CONTEXT>(pCertCtx);
                if (cc.pbCertEncoded == IntPtr.Zero || cc.cbCertEncoded <= 0) return null;
                var raw = new byte[cc.cbCertEncoded];
                Marshal.Copy(cc.pbCertEncoded, raw, 0, cc.cbCertEncoded);
                return X509CertificateLoader.LoadCertificate(raw);
            }
            catch (Exception) { return null; }
            finally
            {
                if (pCertCtx != IntPtr.Zero) CertFreeCertificateContext(pCertCtx);
                if (pCertInfo != IntPtr.Zero) Marshal.FreeHGlobal(pCertInfo);
                if (msg != IntPtr.Zero) CryptMsgClose(msg);
                if (store != IntPtr.Zero) CertCloseStore(store, 0);
            }
        }

        // Publisher subject when validly signed, else null
        public static string Signer(string path)
        {
            using (var cert = LoadSignedCertificate(path))
                return cert != null ? cert.Subject : null;
        }

        static bool Trusted(string path)
        {
            var file = new WinTrustFile { cbStruct = Marshal.SizeOf(typeof(WinTrustFile)), pcwszFilePath = path };
            IntPtr pFile = Marshal.AllocHGlobal(file.cbStruct);
            try
            {
                Marshal.StructureToPtr(file, pFile, false);
                // No UI, no online revocation lookup, a file
                var data = new TrustData { cbStruct = Marshal.SizeOf(typeof(TrustData)), dwUIChoice = 2, fdwRevocationChecks = 0, dwUnionChoice = 1, pFile = pFile, dwStateAction = 1 };
                int result = WinVerifyTrust(new IntPtr(-1), GenericVerifyV2, ref data);
                data.dwStateAction = 2;
                WinVerifyTrust(new IntPtr(-1), GenericVerifyV2, ref data);
                return result == 0;
            }
            finally
            {
                Marshal.DestroyStructure(pFile, typeof(WinTrustFile));
                Marshal.FreeHGlobal(pFile);
            }
        }
    }
}
