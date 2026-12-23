# Prints the section of a PR body under a heading that starts with "Breaking", or else its
# "**Breaking:**" paragraph. Nothing is repaired: text that could restyle or hide the notes exits 3.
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

    # A heading, also in a list or a quote, or made by an underline.
    if (level || $0 ~ /^[ \t>*+0-9.)-]*#+[ \t]|^[ \t>]*(=+|-+)[ \t]*$/) {
      heading = 1
    }
  } else if (level && tolower($0) ~ /^ *#+[ \t]*breaking/) {
    # Only one section is copied, so a second one refuses both.
    heading = heading || section_level
    in_section = !section_level
    section_level = section_level ? section_level : level
  }

  if (level || $0 ~ /^[ \t]*$/ || $0 ~ /^[ \t]*([-*+]|[0-9]+[.)])[ \t]/) {
    in_paragraph = 0
  }

  if (in_paragraph) {
    paragraph = paragraph "\n" $0
  } else if (match(tolower($0), /^[ \t]*([-*+][ \t]+)?\*\*breaking:\*\*[ \t]*/)) {
    again = seen
    seen = 1
    in_paragraph = 1
    paragraph = substr($0, RLENGTH + 1)
  }
}

END {
  text = section_level ? section : paragraph
  sub(/^([ \t]*\n)+/, "", text)
  sub(/[ \t\n]+$/, "", text)

  # Code spans are harmless; a backtick left over, escaped or doubled could fake one.
  prose = text
  gsub(/`[^`\n]*`/, " ", prose)

  # After "...:" comes a list or a code block, which the paragraph leaves out.
  if (heading || length(text) > 1500 || text ~ /``|~~~|\\`/ || prose ~ /`|<[A-Za-z\/!?]|-->/ ||
      prose ~ /(^|[^A-Za-z0-9])@[A-Za-z0-9]/ || (!section_level && (again || text ~ /:$/))) {
    exit 3
  }
  if (text != "") {
    print text
  }
}
