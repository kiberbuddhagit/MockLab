#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
npm --prefix web ci
node web/build.mjs
