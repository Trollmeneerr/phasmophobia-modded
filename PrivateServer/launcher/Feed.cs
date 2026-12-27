/// <summary>Whose releases the launcher trusts. The address they come from is the player's own setting (UpdateSettings).</summary>
internal static class Feed
{
    /// <summary>The public half of the key that signs releases. Publish-Release.ps1 has the other half. Never change this without a reason: launchers that are out there only trust this key.</summary>
    public const string Key = "<RSAKeyValue><Modulus>mWx1vidD2mOGF9r+pGMYiy5giuzHMJ3oLdNML3y/dIPAIGypyiNxxPZzr5BtOxBoN3rswED8erYPBKCy4O3r7fxKWS1zlvcSRkmjQQnQLWBtxuN/F86G4rEGopMJaMSt1cnkc20RMMEmfYpVirjkqIDisn19KhhTSedV4hGUgaB2dAzXwyNK/x4j32mjb+dLOybwkwZg823xyPqn9+j/mTFozZGDV4OF3Q4E5ldsbHCLPVZhbHgDiw7VHnitaKlODY7k66z4VlB1TJrgm1oEjiZO5kXn0mEglDTfkDHRuV95xpZtu9gm4wS5DEiC09ByWOKF7KgcjrSgDJMBXO0/KSq0uRuWhUw92LFTNmHNXjsfsUE9CD1lUIm+Q8cK87Qxp+He0rGGdaeNdcfw86Fi3cemrJuOwMp5lPx7gC1Zdn3DmyUTWC+6OBMGdylIrGL3zl2LcpXpIIJmhDGGuvwhcxpoCSq5uo+EqPGLd9K/V/2hcO53Z4SY1VSvceDWqV7V</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
}
