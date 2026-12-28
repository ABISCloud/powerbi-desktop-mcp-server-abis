# PBIR conformance fixture

`Sample.Report` is a made-up report in the PBIR format. No customer data.

It covers a hidden page, a page missing from `pageOrder`, a hidden group with a child that has a mobile
layout, a slicer, an aggregated column, a renamed field, a measure used only in conditional formatting, a
date hierarchy, field parameters, a default sort, filters and visual interactions.

`expected.legacy.json` and `expected.fingerprint.txt` were written by the converter in ABIS Desktop
(`packages/powerbi-analysis/src/pbir`) from the same files. The test checks that this server gives the same
result. When the mapping changes, change it in both projects and create the expected files again.
