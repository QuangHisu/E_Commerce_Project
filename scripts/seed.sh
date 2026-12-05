#!/usr/bin/env bash
set -euo pipefail
project="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/E_Commerce_Project/E_Commerce_Project.csproj"
if [[ -z "${Seed__Password:-}" ]]; then
  read -r -s -p 'Password for the 10 new sample users (12-128 characters): ' Seed__Password
  echo
fi
export Seed__Password
dotnet run --project "$project" --launch-profile http -- --seed
