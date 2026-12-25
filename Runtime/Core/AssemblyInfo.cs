using System.Runtime.CompilerServices;

// Exposes the internal members (e.g. SaveSlot.Delay) to the edit-mode test assembly.
[assembly: InternalsVisibleTo("MyUnityPackage.Requests.Core.EditorTests")]
