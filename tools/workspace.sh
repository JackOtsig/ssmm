#!/bin/bash
# Builds the release and puts it in workshop/content with the license (MIT: it goes with every copy).
# Then upload with: ModUploader.exe upload -w <this repo>/workshop
set -e
cd "$(dirname "$0")/.."
dotnet run build.cs --dist
rm -rf workshop/content && mkdir workshop/content
cp dist/SSMM/SSMM.{dll,json,pck} workshop/content/
cp LICENSE workshop/content/LICENSE.txt
ls -l workshop/content
