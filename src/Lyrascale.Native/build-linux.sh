#!/bin/sh
# Builds the production Linux native library; run from the repository root: sh src/Lyrascale.Native/build-linux.sh <rid>
# Builds in a glibc 2.28 container and tries to load the result, so that older distributions such as RHEL 8 can use it
set -eu

# almalinux:8
image=almalinux@sha256:768bedc30fe0a536adb0a65d2eddb7caad364e514fbddd0ae9e026975f590342

mkdir -p "artifacts/native/$1"
docker run --rm \
    -v "$PWD:/src" -w /src/src/Lyrascale.Native \
    -v "$(go -C src/Lyrascale.Native env GOROOT):/usr/local/go:ro" \
    -v "$(go env GOMODCACHE):/go/pkg/mod" \
    -v "$(go env GOCACHE):/go/cache" \
    -e GOMODCACHE=/go/pkg/mod -e GOCACHE=/go/cache -e GOTOOLCHAIN=local -e CGO_ENABLED=1 \
    -e OUTPUT="/src/artifacts/native/$1/liblyrascale_native.so" \
    "$image" sh -euc '
        dnf -q -y install gcc
        /usr/local/go/bin/go build -buildmode=c-shared -buildvcs=false -trimpath \
            -ldflags "-s -w" -o "$OUTPUT" .
        /usr/libexec/platform-python -c "import ctypes, os; ctypes.CDLL(os.environ[\"OUTPUT\"])"
    '