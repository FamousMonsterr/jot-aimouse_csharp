#!/usr/bin/env bash
# Creates a persistent self-signed Code Signing certificate ("Jot AI Mouse Local Signer")
# in the user's login keychain so macOS TCC permissions (Input Monitoring, Accessibility,
# Microphone) stay valid across rebuilds and updates of Jot AI Mouse.app.
set -euo pipefail

CERT_NAME="${1:-Jot AI Mouse Local Signer}"
KEYCHAIN="$HOME/Library/Keychains/login.keychain-db"

if security find-identity -p codesigning "$KEYCHAIN" 2>/dev/null | grep -q "$CERT_NAME"; then
    echo "==> Signing identity '$CERT_NAME' already exists in $KEYCHAIN."
    security find-identity -p codesigning "$KEYCHAIN" | grep "$CERT_NAME"
    exit 0
fi

TMPDIR_CERT="$(mktemp -d)"
trap 'rm -rf "$TMPDIR_CERT"' EXIT

cat > "$TMPDIR_CERT/cert.cnf" <<EOF
[ req ]
default_bits       = 2048
distinguished_name = req_dn
x509_extensions    = v3_codesign
prompt             = no

[ req_dn ]
CN = $CERT_NAME

[ v3_codesign ]
basicConstraints = critical, CA:false
keyUsage         = critical, digitalSignature
extendedKeyUsage = critical, codeSigning
EOF

echo "==> Generating 10-year Code Signing certificate '$CERT_NAME'..."
openssl req -x509 -newkey rsa:2048 -nodes \
    -keyout "$TMPDIR_CERT/key.pem" \
    -out "$TMPDIR_CERT/cert.pem" \
    -days 3650 \
    -config "$TMPDIR_CERT/cert.cnf" 2>/dev/null

PASS="jot-local-dev-p12"
# OpenSSL 3 defaults to AES-256/SHA-256 PKCS#12 which older macOS security(1) may reject;
# try -legacy first, fall back to standard flags for LibreSSL.
if openssl pkcs12 -help 2>&1 | grep -q -- "-legacy"; then
    openssl pkcs12 -export -legacy \
        -inkey "$TMPDIR_CERT/key.pem" \
        -in "$TMPDIR_CERT/cert.pem" \
        -out "$TMPDIR_CERT/cert.p12" \
        -passout "pass:$PASS"
else
    openssl pkcs12 -export \
        -inkey "$TMPDIR_CERT/key.pem" \
        -in "$TMPDIR_CERT/cert.pem" \
        -out "$TMPDIR_CERT/cert.p12" \
        -passout "pass:$PASS"
fi

echo "==> Importing '$CERT_NAME' into $KEYCHAIN..."
security import "$TMPDIR_CERT/cert.p12" \
    -k "$KEYCHAIN" \
    -P "$PASS" \
    -T /usr/bin/codesign \
    -T /usr/bin/security

echo "==> Available code-signing identities:"
security find-identity -p codesigning "$KEYCHAIN"
echo "==> Done! Future runs of ./scripts/build-spm.sh will automatically sign with '$CERT_NAME'."
