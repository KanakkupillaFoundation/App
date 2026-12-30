# Localization scope

English is the complete base resource dictionary. Eleven additional dictionaries provide
translated shared screens and the accepted Budget, Category and Goal feature resources. They
intentionally fall back to English for keys that have no translated override; the current product
does not claim complete translation of every workflow in all twelve languages.

Every translated override must preserve the English meaning, composite placeholders and
accessibility meaning. User-authored names and notes remain exact. Runtime language changes use
the existing dynamic-resource mechanism and shared packaged fonts.

Setup guidance describes choosing base currency and how to begin, without registration or an
internet requirement. It must not instruct people to enter obsolete mandatory income/account
steps or promise edits/deletion that conflict with preserved opening evidence.

New accepted features should define their translation scope explicitly and retain placeholder
parity checks. Resource presence alone cannot establish glyph shaping, clipping, screen-reader
quality or native maximum-text acceptance; those remain platform verification gates.
