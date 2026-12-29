using System.Reflection;
using System.Runtime.CompilerServices;
using SIL.LCModel.Core.WritingSystems;
using SIL.LCModel.Utils;

namespace FwDataMiniLcmBridge.Tests.Fixtures;

/// <summary>
/// liblcm copies each changed writing system to a folder (C:\ProgramData\SIL\WritingSystemRepository) that all of this computer's
/// projects take new ones from, also those of an installed FLEx. The tests get a folder of their own. It works for every test project
/// that uses <see cref="FwDataTestsKernel"/>. Without it they change the developer's files, and test runs at the same time fail.
/// </summary>
internal static class TestWritingSystems
{
    [ModuleInitializer]
    internal static void UseOwnFolder()
    {
        var folder = Directory.CreateTempSubdirectory("fw-lite-test-writing-systems-").FullName;
        // liblcm only makes it with another folder for its own tests
        var repository = (CoreGlobalWritingSystemRepository)Activator.CreateInstance(typeof(CoreGlobalWritingSystemRepository),
            BindingFlags.Instance | BindingFlags.NonPublic, null, [folder], null)!;
        SingletonsContainer.Add(typeof(CoreGlobalWritingSystemRepository).FullName!, repository);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (IOException)
            {
                // It's in the temp folder
            }
        };
    }
}
