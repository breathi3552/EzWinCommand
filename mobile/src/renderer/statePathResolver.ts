/**
 * StatePathResolver:
 * Resolves paths like "$state.property.subproperty" and interpolates templates
 * such as "$state.artist - $state.title" against plugin state dictionaries.
 * Also resolves binary resource URLs.
 */

const STATE_TEMPLATE_REGEX = /\$state(\.[a-zA-Z0-9_]+)+/g;

export class StatePathResolver {
  public static resolveValue(path: any, state: Record<string, any> | null | undefined): any {
    if (typeof path !== "string" || !path.startsWith("$state")) {
      return path;
    }

    if (!state || typeof state !== "object") {
      return null;
    }

    const segments = path.split(".").filter(Boolean);
    // segments[0] is "$state"
    let current: any = state;

    for (let i = 1; i < segments.length; i++) {
      const propName = segments[i];
      if (current !== null && typeof current === "object" && propName in current) {
        current = current[propName];
      } else {
        return null;
      }
    }

    return current;
  }

  public static resolveTemplate(
    template: string,
    state: Record<string, any> | null | undefined
  ): string {
    if (!template || typeof template !== "string" || !template.includes("$state")) {
      return template ?? "";
    }

    return template.replace(STATE_TEMPLATE_REGEX, (match) => {
      const val = StatePathResolver.resolveValue(match, state);
      return val !== null && val !== undefined ? String(val) : "";
    });
  }

  public static resolveResourceUrl(
    source: string | null | undefined,
    baseUrl: string
  ): string | null {
    if (!source || typeof source !== "string") {
      return null;
    }

    const trimmed = source.trim();
    if (!trimmed) {
      return null;
    }

    const cleanBase = baseUrl.replace(/\/+$/, "");
    if (trimmed.startsWith("http://") || trimmed.startsWith("https://")) {
      return trimmed;
    }

    if (trimmed.startsWith("/api/v3/resources/")) {
      return `${cleanBase}${trimmed}`;
    }

    if (trimmed.startsWith("api/v3/resources/")) {
      return `${cleanBase}/${trimmed}`;
    }

    // Direct hash
    return `${cleanBase}/api/v3/resources/${trimmed}`;
  }
}
