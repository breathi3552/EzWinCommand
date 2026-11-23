/**
 * StatePathResolver:
 * Resolves paths like "$state.property.subproperty" and interpolates templates
 * such as "$state.artist - $state.title" against plugin state dictionaries.
 * Also resolves binary resource URLs.
 */

const STATE_TEMPLATE_REGEX = /\$state(\.[a-zA-Z0-9_]+)+/g;

export class StatePathResolver {
  public static resolveValue(path: unknown, state: Record<string, unknown> | null | undefined): unknown {
    if (typeof path !== "string") {
      return path;
    }

    if (StatePathResolver.isConditionExpression(path)) {
      return StatePathResolver.evaluateCondition(state, path);
    }

    if (!path.startsWith("$state")) {
      return path;
    }

    return StatePathResolver.resolveRawPath(path, state);
  }

  public static resolveRawPath(path: string, state: Record<string, unknown> | null | undefined): unknown {
    if (!state || typeof state !== "object" || typeof path !== "string") {
      return null;
    }

    const normalized = path.trim().startsWith("$state") ? path.trim() : `$state.${path.trim()}`;
    const segments = normalized.split(".").filter(Boolean);
    // segments[0] is "$state"
    let current: unknown = state;

    for (let i = 1; i < segments.length; i++) {
      const propName = segments[i];
      if (current !== null && typeof current === "object" && propName in current) {
        current = (current as Record<string, unknown>)[propName];
      } else {
        return null;
      }
    }

    return current;
  }

  public static isConditionExpression(expr: string): boolean {
    if (!expr || typeof expr !== "string") return false;
    const trimmed = expr.trim();
    if (trimmed.startsWith("!")) return true;
    if (
      trimmed.includes("==") ||
      trimmed.includes("!=") ||
      trimmed.includes(">=") ||
      trimmed.includes("<=") ||
      trimmed.includes("&&") ||
      trimmed.includes("||")
    ) {
      return true;
    }
    if (trimmed.includes(">") || trimmed.includes("<")) {
      return true;
    }
    return false;
  }

  public static evaluateCondition(
    state: Record<string, unknown> | null | undefined,
    expression?: string | null,
    defaultValue: boolean = true
  ): boolean {
    // Tolerate swapped arguments (expression, state, defaultValue)
    if (typeof state === "string" && (typeof expression === "object" || typeof expression === "undefined")) {
      const tmp = state;
      state = expression as Record<string, unknown> | null | undefined;
      expression = tmp;
    }

    if (!expression || typeof expression !== "string" || expression.trim().length === 0) {
      return defaultValue;
    }

    const expr = expression.trim();
    return StatePathResolver.evaluateOrExpression(expr, state ?? {});
  }

  private static evaluateOrExpression(expr: string, state: Record<string, unknown>): boolean {
    const terms = StatePathResolver.splitTopLevel(expr, "||");
    if (terms.length > 1) {
      for (const term of terms) {
        if (StatePathResolver.evaluateAndExpression(term, state)) {
          return true;
        }
      }
      return false;
    }
    return StatePathResolver.evaluateAndExpression(expr, state);
  }

  private static evaluateAndExpression(expr: string, state: Record<string, unknown>): boolean {
    const terms = StatePathResolver.splitTopLevel(expr, "&&");
    if (terms.length > 1) {
      for (const term of terms) {
        if (!StatePathResolver.evaluateUnaryOrBinary(term, state)) {
          return false;
        }
      }
      return true;
    }
    return StatePathResolver.evaluateUnaryOrBinary(expr, state);
  }

  private static evaluateUnaryOrBinary(expr: string, state: Record<string, unknown>): boolean {
    const trimmed = expr.trim();
    if (trimmed.length === 0) return true;

    if (trimmed.startsWith("(") && trimmed.endsWith(")") && StatePathResolver.isEnclosedByParens(trimmed)) {
      return StatePathResolver.evaluateOrExpression(trimmed.slice(1, -1), state);
    }

    if (trimmed.startsWith("!")) {
      const inner = trimmed.slice(1).trim();
      return !StatePathResolver.evaluateUnaryOrBinary(inner, state);
    }

    const ops = ["==", "!=", ">=", "<=", ">", "<"];
    for (const op of ops) {
      const opIndex = StatePathResolver.findOperatorIndex(trimmed, op);
      if (opIndex >= 0) {
        const leftRaw = trimmed.slice(0, opIndex).trim();
        const rightRaw = trimmed.slice(opIndex + op.length).trim();
        const leftVal = StatePathResolver.evaluateOperand(leftRaw, state);
        const rightVal = StatePathResolver.evaluateOperand(rightRaw, state);
        return StatePathResolver.compareValues(leftVal, rightVal, op);
      }
    }

    const singleVal = StatePathResolver.evaluateOperand(trimmed, state);
    return StatePathResolver.isTruthy(singleVal);
  }

  private static findOperatorIndex(expr: string, op: string): number {
    let inSingleQuote = false;
    let inDoubleQuote = false;
    let parenDepth = 0;

    for (let i = 0; i <= expr.length - op.length; i++) {
      const c = expr[i];
      if (c === "'" && !inDoubleQuote) {
        inSingleQuote = !inSingleQuote;
        continue;
      }
      if (c === '"' && !inSingleQuote) {
        inDoubleQuote = !inDoubleQuote;
        continue;
      }
      if (inSingleQuote || inDoubleQuote) {
        continue;
      }

      if (c === "(") parenDepth++;
      else if (c === ")") parenDepth--;

      if (parenDepth === 0 && expr.slice(i, i + op.length) === op) {
        if ((op === ">" || op === "<") && i + 1 < expr.length && expr[i + 1] === "=") {
          continue;
        }
        if (op === "!" && i + 1 < expr.length && expr[i + 1] === "=") {
          continue;
        }
        return i;
      }
    }
    return -1;
  }

  private static splitTopLevel(expr: string, delimiter: string): string[] {
    const result: string[] = [];
    let inSingleQuote = false;
    let inDoubleQuote = false;
    let parenDepth = 0;
    let lastIndex = 0;

    for (let i = 0; i <= expr.length - delimiter.length; i++) {
      const c = expr[i];
      if (c === "'" && !inDoubleQuote) {
        inSingleQuote = !inSingleQuote;
        continue;
      }
      if (c === '"' && !inSingleQuote) {
        inDoubleQuote = !inDoubleQuote;
        continue;
      }
      if (inSingleQuote || inDoubleQuote) {
        continue;
      }

      if (c === "(") parenDepth++;
      else if (c === ")") parenDepth--;

      if (parenDepth === 0 && expr.slice(i, i + delimiter.length) === delimiter) {
        result.push(expr.slice(lastIndex, i).trim());
        lastIndex = i + delimiter.length;
        i += delimiter.length - 1;
      }
    }

    if (lastIndex < expr.length) {
      result.push(expr.slice(lastIndex).trim());
    }

    return result;
  }

  private static isEnclosedByParens(expr: string): boolean {
    if (!expr.startsWith("(") || !expr.endsWith(")")) return false;
    let depth = 0;
    for (let i = 0; i < expr.length - 1; i++) {
      if (expr[i] === "(") depth++;
      else if (expr[i] === ")") depth--;
      if (depth === 0) return false;
    }
    return true;
  }

  private static evaluateOperand(operand: string, state: Record<string, unknown>): unknown {
    const trimmed = operand.trim();
    if (trimmed.length === 0) return null;

    // String literals
    if (
      (trimmed.startsWith("'") && trimmed.endsWith("'")) ||
      (trimmed.startsWith('"') && trimmed.endsWith('"'))
    ) {
      return trimmed.slice(1, -1);
    }

    // Null literal
    if (trimmed.toLowerCase() === "null") {
      return null;
    }

    // Boolean literals
    if (trimmed.toLowerCase() === "true") return true;
    if (trimmed.toLowerCase() === "false") return false;

    // Numeric literals
    if (/^-?\d+(\.\d+)?$/.test(trimmed)) {
      const num = Number(trimmed);
      if (!isNaN(num)) return num;
    }

    // State path resolution: handle $state.xxx or shorthand xxx
    return StatePathResolver.resolveRawPath(trimmed, state);
  }

  private static compareValues(left: unknown, right: unknown, op: string): boolean {
    if (op === "==") {
      return StatePathResolver.areEqual(left, right);
    }
    if (op === "!=") {
      return !StatePathResolver.areEqual(left, right);
    }

    if (StatePathResolver.isNumeric(left) && StatePathResolver.isNumeric(right)) {
      const dLeft = Number(left);
      const dRight = Number(right);
      switch (op) {
        case ">":
          return dLeft > dRight;
        case "<":
          return dLeft < dRight;
        case ">=":
          return dLeft >= dRight;
        case "<=":
          return dLeft <= dRight;
        default:
          return false;
      }
    }

    const sLeft = left !== null && left !== undefined ? String(left) : "";
    const sRight = right !== null && right !== undefined ? String(right) : "";
    switch (op) {
      case ">":
        return sLeft > sRight;
      case "<":
        return sLeft < sRight;
      case ">=":
        return sLeft >= sRight;
      case "<=":
        return sLeft <= sRight;
      default:
        return false;
    }
  }

  private static areEqual(left: unknown, right: unknown): boolean {
    if ((left === null || left === undefined) && (right === null || right === undefined)) {
      return true;
    }
    if (left === null || left === undefined || right === null || right === undefined) {
      return false;
    }

    // Boolean comparison (align with desktop: boolean vs string true/false)
    if (typeof left === "boolean" || typeof right === "boolean") {
      const bLeft =
        typeof left === "boolean"
          ? left
          : String(left).toLowerCase() === "true"
          ? true
          : String(left).toLowerCase() === "false"
          ? false
          : null;
      const bRight =
        typeof right === "boolean"
          ? right
          : String(right).toLowerCase() === "true"
          ? true
          : String(right).toLowerCase() === "false"
          ? false
          : null;
      if (bLeft !== null && bRight !== null) {
        return bLeft === bRight;
      }
    }

    if (StatePathResolver.isNumeric(left) && StatePathResolver.isNumeric(right)) {
      return Math.abs(Number(left) - Number(right)) < 1e-9;
    }

    return String(left) === String(right);
  }

  private static isNumeric(val: unknown): boolean {
    if (val === null || val === undefined || typeof val === "boolean") return false;
    if (typeof val === "number") return !isNaN(val);
    if (typeof val === "string") {
      const trimmed = val.trim();
      if (trimmed.length === 0) return false;
      return !isNaN(Number(trimmed));
    }
    return false;
  }

  private static isTruthy(val: unknown): boolean {
    if (val === null || val === undefined) return false;
    if (typeof val === "boolean") return val;
    if (typeof val === "string") {
      const s = val.trim();
      return s.length > 0 && s.toLowerCase() !== "false" && s !== "0";
    }
    if (typeof val === "number") {
      return !isNaN(val) && Math.abs(val) > 1e-9;
    }
    if (Array.isArray(val)) return val.length > 0;
    if (typeof val === "object") return Object.keys(val).length > 0;
    return Boolean(val);
  }

  public static resolveTemplate(
    template: string,
    state: Record<string, unknown> | null | undefined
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
