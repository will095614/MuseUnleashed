// BuildInfo.cs - Build provenance constants (commit SHA only, no version numbers).
// scripts/build-installer.ps1 replaces this file with a generated temp copy during build
// so the working tree stays clean while embedding the exact git commit SHA.

namespace MuseUnleashedSetup
{
    static class BuildInfo
    {
        public const string CommitSha = "local-source";
        public const string BuiltUtc = "unknown";
        public const string RepoUrl = "https://github.com/will095614/MuseUnleashed";
        public const string ReleaseUrl = "https://github.com/will095614/MuseUnleashed/releases/tag/latest";
    }
}
