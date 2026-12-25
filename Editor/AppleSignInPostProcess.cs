#if UNITY_IOS
using AppleAuth.Editor;
using MyUnityPackage.Toolkit;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

namespace MyUnityPackage.Requests.Editor
{
    /// <summary>
    /// Adds the "Sign in with Apple" capability to the Xcode project: without it, the Apple window fails at once with
    /// the error 1000. Only compiled when the Apple plugin is installed.
    /// </summary>
    internal static class AppleSignInPostProcess
    {
        // Early, so that the scripts of the game find the entitlements file already set in the project.
        private const int CallbackOrder = 1;
        private const string EntitlementsSetting = "CODE_SIGN_ENTITLEMENTS";
        private const string DefaultEntitlementsFile = "Unity-iPhone.entitlements";

        [PostProcessBuild(CallbackOrder)]
        private static void OnPostProcessBuild(BuildTarget target, string buildPath)
        {
            if (target == BuildTarget.iOS) AddCapability(PBXProject.GetPBXProjectPath(buildPath));
        }

        internal static void AddCapability(string projectPath)
        {
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string appTarget = project.GetUnityMainTargetGuid();

            string entitlements = project.GetBuildPropertyForAnyConfig(appTarget, EntitlementsSetting);
            if (string.IsNullOrEmpty(entitlements)) entitlements = DefaultEntitlementsFile;

            var capabilities = new ProjectCapabilityManager(projectPath, entitlements, null, appTarget);
            capabilities.AddSignInWithAppleWithCompatibility();
            capabilities.WriteToFile();

            MUPLogger.Info($"[AppleSignInPostProcess] \"Sign in with Apple\" added to {entitlements}.");
        }
    }
}
#endif
