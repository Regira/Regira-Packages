using NUnit.Framework;

// Deliberately serial, and staying that way. LicensingTests, LicenseStatusTests and ReleaseStatusTests all write the
// process-wide LicenseValidator.TestPublicKey, and LicensingTests swaps Console.Out/Console.Error to capture
// output. Marking them [NonParallelizable] would leave almost nothing to run in parallel across five files,
// and the alternative — reshaping a production static to suit the tests — is not worth it here.
