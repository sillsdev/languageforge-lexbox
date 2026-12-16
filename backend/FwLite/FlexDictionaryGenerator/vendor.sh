#!/usr/bin/env bash
# Copies FLEx's dictionary HTML generator sources out of a FieldWorks checkout into Vendored/.
# Whole files are copied unchanged; nothing in Vendored/ is edited by hand.
# Excerpts are line ranges from classes that also hold FLEx UI code.
# Vendored from FieldWorks commit bd0608da7 (2026-10-08).
set -euo pipefail
FW="${1:-/c/dev/FieldWorks}"
V="$(dirname "$0")/Vendored"
mkdir -p "$V/xWorks"

for f in ConfiguredLcmGenerator LcmXhtmlGenerator CssGenerator ILcmContentGenerator DictionaryConfigurationModel \
         ConfigurableDictionaryNode DictionaryNodeOptions DictionaryPublicationDecorator PictureConfiguration \
         HeadWordNumbersHelper StringFragment xWorksStrings.Designer; do
  cp "$FW/Src/xWorks/$f.cs" "$V/xWorks/"
done
cp "$FW/Src/xWorks/xWorksStrings.resx" "$V/xWorks/"
cp "$FW/Src/Common/Framework/ExportStyleInfo.cs" "$V/"
cp "$FW/Src/Common/FwUtils/Unicode.cs" "$FW/Src/Common/FwUtils/FontFeatureSettings.cs" "$V/"

excerpt() { # excerpt <source> <dest> <header> <ranges...>
  local src="$1" dest="$2" header="$3"; shift 3
  { printf '// Excerpt of %s from FieldWorks (LGPL 2.1 or later), lines %s.\n' "${src#$FW/}" "$*"
    printf '// Only the static helpers the generator calls; the FLEx UI code around them is left out.\n'
    printf '%b\n' "$header"
    for r in "$@"; do sed -n "${r}p" "$src"; echo; done
    printf '\t}\n}\n'
  } > "$dest"
}

excerpt "$FW/Src/xWorks/DictionaryConfigurationController.cs" "$V/xWorks/DictionaryConfigurationController.Excerpt.cs" \
'using System;\nusing System.Collections.Generic;\nusing System.IO;\nusing System.Linq;\nusing System.Text;\nusing SIL.LCModel.Core.Cellar;\nusing SIL.LCModel.Core.WritingSystems;\nusing SIL.FieldWorks.Common.Controls;\nusing SIL.LCModel.Core.KernelInterfaces;\nusing SIL.FieldWorks.Common.FwUtils;\nusing SIL.LCModel;\nusing SIL.LCModel.Application;\nusing SIL.LCModel.DomainImpl;\nusing SIL.LCModel.DomainServices;\nusing SIL.LCModel.Infrastructure;\nusing XCore;\n\nnamespace SIL.FieldWorks.XWorks\n{\n\tinternal class DictionaryConfigurationController\n\t{' \
  156,206 860,1151 1213,1637 1721,1741

excerpt "$FW/Src/Common/Controls/XMLViews/ConfiguredExport.cs" "$V/ConfiguredExport.Excerpt.cs" \
'using System;\nusing System.Globalization;\nusing System.Collections.Generic;\nusing System.Text;\nusing System.Text.RegularExpressions;\nusing System.Diagnostics;\nusing System.Linq;\nusing Icu.Collation;\nusing SIL.LCModel.Core.Text;\nusing SIL.LCModel.Core.WritingSystems;\nusing SIL.LCModel.Utils;\nusing SIL.LCModel;\nusing SIL.LCModel.DomainServices;\nusing SIL.LCModel.Core.KernelInterfaces;\nusing SIL.WritingSystems;\n\nnamespace SIL.FieldWorks.Common.Controls\n{\n\tpublic class ConfiguredExport\n\t{' \
  53,68 636,771 780,1017
excerpt "$FW/Src/xWorks/DictionaryDetailsView/SpecialCharacterHandling.cs" "$V/xWorks/SpecialCharacterHandling.Excerpt.cs" 'using System;
using System.Collections.Generic;

namespace SIL.FieldWorks.XWorks.DictionaryDetailsView
{
	public static class SpecialCharacterHandling
	{'   16,60 90,122
echo "Vendored into $V"
