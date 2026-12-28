namespace TotalWarModTool.Updates;

/// <summary>Why an update could not be prepared.</summary>
public enum UpdateProblem
{
    None, NoSignedPackage, BadSignature, InvalidManifest, TestPackage, VersionMismatch, NotNewer, ProtocolTooNew,
    AssetMissing, SizeMismatch, HashMismatch, InvalidPackage, FileError, Network, AlreadyRunning,
}
