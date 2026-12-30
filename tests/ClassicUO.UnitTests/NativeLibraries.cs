using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClassicUO.UnitTests
{
    internal static class NativeLibraries
    {
        /// <summary>
        /// Linux does not look in the test folder for the libraries another library needs, so FNA3D cannot
        /// find SDL3 there. Loading SDL3 first settles that. The client itself does not need this.
        /// </summary>
        [ModuleInitializer]
        internal static void Load()
        {
            if (OperatingSystem.IsLinux())
            {
                NativeLibrary.TryLoad(Path.Combine(AppContext.BaseDirectory, "libSDL3.so.0"), out _);
            }
        }
    }
}
