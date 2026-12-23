# Prints how a PR body says to migrate: the section under a heading that starts with "Breaking",
# or without one the paragraph that starts with "**Breaking:**". The body is untrusted and nothing
# is repaired: text that could restyle or hide what follows it is not copied, and the exit is 3.

{
  sub(/\r$/, "")
  level = 0

  if (match($0, /^ ? ? ?#+([ \t]|$)/)) {
    match($0, /#+/)
    level = RLENGTH
  }

  if (level && level <= section_level) {
    in_section = 0
  }

  if (in_section) {
    section = section $0 "\n"

    # A heading, also one that an underline makes of the line before.
    if (level || $0 ~ /^ ? ? ?(=+|-+)[ \t]*$/) {
      heading = 1
    }
  } else if (level && !section_level && tolower($0) ~ /^ *#+[ \t]*breaking/) {
    in_section = 1
    section_level = level
  }

  if (level || $0 ~ /^[ \t]*$/ || $0 ~ /^[ \t]*([-*+]|[0-9]+[.)])[ \t]/) {
    in_paragraph = 0
  }

  if (in_paragraph) {
    paragraph = paragraph "\n" $0
  } else if (!seen && match(tolower($0), /^[ \t]*([-*+][ \t]+)?\*\*breaking:\*\*[ \t]*/)) {
    seen = 1
    in_paragraph = 1
    paragraph = substr($0, RLENGTH + 1)
  }
}

END {
  text = section_level ? section : paragraph
  sub(/^([ \t]*\n)+/, "", text)
  sub(/[ \t\n]+$/, "", text)

  # Tags and mentions are harmless inside a code span.
  prose = text
  gsub(/`[^`\n]*`/, "", prose)

  # After "...:" comes a list or a code block, which the paragraph leaves out.
  if (heading || length(text) > 1500 || text ~ /```|~~~/ || prose ~ /<[A-Za-z\/!?]|-->/ ||
      prose ~ /(^|[^A-Za-z0-9_])@[A-Za-z0-9]/ || (!section_level && text ~ /:$/)) {
    exit 3
  }
  if (text != "") {
    print text
  }
}
