/* SPDX-License-Identifier: BSD-3-Clause */
using System;
using System.Runtime.InteropServices;

namespace LibreMetaverse.Imaging
{
    /// <summary>Decodes JPEG 2000 using the native decoder supplied by the application.</summary>
    internal static class NativeJ2kDecoder
    {
        [DllImport("khorsopenjpeg", CallingConvention = CallingConvention.Cdecl)]
        private static extern int khors_j2k_decode(byte[] data, UIntPtr length, out IntPtr buffer,
            out UIntPtr bufferLength, out int width, out int height, out int components);
        [DllImport("khorsopenjpeg", CallingConvention = CallingConvention.Cdecl)]
        private static extern void khors_j2k_free(IntPtr buffer);

        internal static ManagedImage? Decode(byte[] data)
        {
            IntPtr buffer = IntPtr.Zero;
            try
            {
                if (khors_j2k_decode(data, (UIntPtr)(uint)data.Length, out buffer, out UIntPtr length,
                    out int width, out int height, out int components) != 1 || buffer == IntPtr.Zero)
                    return null;
                long pixels = (long)width * height;
                // Match the defaults of AssetTexture.MaxDimension and MaxComponents,
                // not the limits of the JPEG 2000 format itself.
                if (width < 1 || width > 2048 || height < 1 || height > 2048 ||
                    components < 1 || components > 5 || length.ToUInt64() != (ulong)pixels * (ulong)components)
                    return null;
                byte[] bytes = new byte[checked((int)(pixels * components))];
                Marshal.Copy(buffer, bytes, 0, bytes.Length);
                var image = new ManagedImageCreator().Create(width, height, components, bytes).As<ManagedImage>();
                if (components == 5)
                {
                    // The legacy JPEG 2000 decoder uses component 4 for Alpha and 5 for Bump.
                    // This preserves the result of KhorsViewer's former post-decode swap.
                    (image.Alpha, image.Bump) = (image.Bump, image.Alpha);
                }
                return image;
            }
            finally
            {
                if (buffer != IntPtr.Zero) khors_j2k_free(buffer);
            }
        }
    }
}
