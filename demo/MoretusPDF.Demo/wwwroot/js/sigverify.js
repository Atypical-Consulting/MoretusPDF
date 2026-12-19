// The signature check of MoretusPDF Studio, imported on demand by Pages/SignPage.razor as "./js/sigverify.js", so no
// other page downloads it. .NET has no RSA or ECDsa in the browser: the page decodes the CMS in C# and hands the
// signer's public key, the signature value and the signed attributes to Web Crypto here. Nothing leaves the page.

/**
 * Verifies a signature value with Web Crypto.
 * - algorithm: "RSASSA-PKCS1-v1_5" or "ECDSA"; hash: "SHA-256", "SHA-384" or "SHA-512"; namedCurve: "P-256"... for ECDSA.
 * - spki: the signer's SubjectPublicKeyInfo (DER); signature: the value (IEEE P1363 r || s for ECDSA); data: the DER
 *   SET OF signed attributes, the bytes the signer signed.
 * Returns true or false. Throws an Error whose message says why when the key or the input cannot be used (the page
 * shows it): an unsupported curve, a malformed key, or no Web Crypto (an insecure context).
 */
export async function verify(algorithm, hash, namedCurve, spki, signature, data) {
    const subtle = globalThis.crypto?.subtle;
    if (!subtle) {
        throw new Error("Web Crypto is not available: the page must be served over HTTPS (or from localhost).");
    }

    const ecdsa = algorithm === "ECDSA";
    const importParams = ecdsa ? { name: "ECDSA", namedCurve } : { name: "RSASSA-PKCS1-v1_5", hash };
    const verifyParams = ecdsa ? { name: "ECDSA", hash } : { name: "RSASSA-PKCS1-v1_5" };
    try {
        const key = await subtle.importKey("spki", spki, importParams, false, ["verify"]);
        return await subtle.verify(verifyParams, key, signature, data);
    } catch (error) {
        throw new Error(`${error?.name ?? "Error"}: ${error?.message ?? error}`);
    }
}
