# Filters for scripts/release-notes.sh. The input is untrusted text (PR titles and bodies).
#
#   -v mode=extract   prints the breaking section of a PR body: a "## Breaking" or
#                     "## Breaking Change" section, or a paragraph or list item that starts with
#                     "**Breaking:**". Headings in it become bold text.
#   -v mode=escape    prints each line with HTML escaped outside code spans.
#
# HTML comments are dropped and every "<" outside code is escaped, so that nothing in the text can
# hide or restyle what follows it.

# The line without HTML comments and with "<" escaped, both outside code spans.
function safe(text,    out, ticks, rest, end, at) {
  out = ""

  while (text != "") {
    if (comment) {
      at = index(text, "-->")

      if (!at) {
        return out
      }

      text = substr(text, at + 3)
      comment = 0
    } else if (match(text, /^`+/)) {
      ticks = substr(text, 1, RLENGTH)
      rest = substr(text, RLENGTH + 1)
      end = closing(rest, ticks)
      out = out ticks

      if (end) {
        out = out substr(rest, 1, end + length(ticks) - 1)
        rest = substr(rest, end + length(ticks))
      }

      text = rest
    } else if (index(text, "<!--") == 1) {
      comment = 1
      text = substr(text, 5)
    } else {
      out = out (substr(text, 1, 1) == "<" ? "&lt;" : substr(text, 1, 1))
      text = substr(text, 2)
    }
  }

  return out
}

# Where a run of exactly as many backticks as `ticks` starts, or 0.
function closing(text, ticks,    offset) {
  offset = 0

  while (match(text, /`+/)) {
    if (RLENGTH == length(ticks)) {
      return offset + RSTART
    }

    offset += RSTART + RLENGTH - 1
    text = substr(text, RSTART + RLENGTH)
  }

  return 0
}

function emit(text) {
  if (text ~ /^[ \t]*$/) {
    blank = printed
    return
  }

  if (blank) {
    print ""
    blank = 0
  }

  print text
  printed = 1
}

function indent_of(text) {
  match(text, /^[ \t]*/)
  return RLENGTH
}

function is_item(text) {
  return text ~ /^[ \t]*([-*+]|[0-9]+[.)])[ \t]/
}

mode == "escape" {
  print safe($0)
  next
}

{
  sub(/\r$/, "")
  is_fence = 0

  if (fence == "") {
    if (!comment && match($0, /^[ \t]*(```+|~~~+)/)) {
      fence = substr($0, 1, RLENGTH)
      sub(/^[ \t]*/, "", fence)
      is_fence = 1
    }
  } else {
    stripped = $0
    sub(/^[ \t]*/, "", stripped)
    sub(/[ \t]*$/, "", stripped)

    if (index(stripped, fence) == 1 && stripped ~ /^(`+|~+)$/) {
      fence = ""
    }

    is_fence = 1
  }

  line = is_fence ? $0 : safe($0)
  level = 0

  if (!is_fence && match(line, /^ ? ? ?#+([ \t]|$)/)) {
    title = substr(line, RLENGTH + 1)
    hashes = substr(line, 1, RLENGTH)
    level = gsub(/#/, "", hashes)
    sub(/[ \t#]*$/, "", title)
  }

  lower = tolower(level ? title : line)

  if (level && lower ~ /^[^a-z]*breaking([ \t-]+changes?)?([ \t]*[:(].*)?$/) {
    state = "section"
    section_level = level
    blank = printed
    next
  }

  if (state == "section") {
    if (level && level <= section_level) {
      state = ""
    } else if (level) {
      emit("**" title "**")
      next
    } else {
      # A line of "=" or "-" would turn the line before it into a heading.
      emit(!is_fence && line ~ /^[ \t]*(=+|-+)[ \t]*$/ ? "" : line)
      next
    }
  }

  if (state == "paragraph") {
    ends = 0

    if (!is_fence) {
      if (level) {
        ends = 1
      } else if (line ~ /^[ \t]*$/) {
        # After "...:" the list or code block that follows belongs to the paragraph.
        if (expects_block) {
          emit("")
          next
        }

        ends = 1
      } else if (item && is_item(line) && indent_of(line) <= item_indent) {
        ends = 1
      }
    }

    if (!ends) {
      expects_block = 0

      # A continuation line of a list item loses the indentation that the item gave it.
      if (item && !is_item(line)) {
        strip = item_indent + 2

        while (strip-- > 0) {
          sub(/^ /, "", line)
        }
      }

      emit(line)
      next
    }

    state = ""
  }

  if (!is_fence && match(lower, /^[ \t]*([-*+][ \t]+)?\*\*breaking([ -]changes?)?(:\*\*|\*\*[ \t]*:)[ \t]*/)) {
    rest = substr(line, RLENGTH + 1)
    item = is_item(line)
    item_indent = indent_of(line)
    state = "paragraph"
    expects_block = (rest == "" || rest ~ /:$/)
    blank = printed
    emit(rest)
  }
}

END {
  if (mode == "extract" && printed && fence != "") {
    print fence
  }
}
