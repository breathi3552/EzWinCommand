import { ApiError } from "./ezwinApiClient";

export interface SseEvent {
  event?: string;
  data: string;
  id?: string;
}

export type SseEventHandler = (event: SseEvent) => void | Promise<void>;
export type SseErrorHandler = (error: unknown) => void;

export interface ISseConnection {
  close(): void;
}

export interface ISseClient {
  connect(
    url: string,
    headers: Record<string, string>,
    onEvent: SseEventHandler,
    onError: SseErrorHandler
  ): ISseConnection;
}

export interface XhrSseClientOptions {
  xhrFactory?: () => XMLHttpRequest;
  maxBufferLength?: number;
}

/**
 * Default maximum length of xhr.responseText before initiating smooth reconnect (512KB).
 * Prevents unbounded memory growth in long-running React Native event streams.
 */
export const DEFAULT_MAX_SSE_BUFFER_LENGTH = 512 * 1024;

/**
 * XMLHttpRequest-based streaming SSE client for React Native Android / iOS.
 * RN Android's fetch engine does not support response.body.getReader() streaming,
 * causing silent failure. XHR with onprogress and readyState 3 allows incremental slicing.
 */
interface SseParserState {
  currentEvent: string;
  currentData: string;
  currentId: string;
  discardNextLf: boolean;
}

function parseSseBuffer(
  buffer: string,
  state: SseParserState,
  onEvent: SseEventHandler
): { remainingBuffer: string; lastDispatchedId: string | null } {
  let pos = 0;
  let lastId: string | null = null;

  if (state.discardNextLf && buffer.length > 0) {
    state.discardNextLf = false;
    if (buffer.charCodeAt(0) === 10) {
      pos = 1;
    }
  }

  while (pos < buffer.length) {
    let lineEnd = -1;
    let delimiterLength = 0;

    for (let i = pos; i < buffer.length; i++) {
      const ch = buffer.charCodeAt(i);
      if (ch === 10) {
        // LF (\n)
        lineEnd = i;
        delimiterLength = 1;
        break;
      } else if (ch === 13) {
        // CR (\r)
        if (i + 1 < buffer.length && buffer.charCodeAt(i + 1) === 10) {
          // CRLF (\r\n)
          lineEnd = i;
          delimiterLength = 2;
        } else {
          // Standalone CR (\r)
          lineEnd = i;
          delimiterLength = 1;
          if (i + 1 === buffer.length) {
            // \r at the very end of buffer; if next chunk starts with \n, discard it
            state.discardNextLf = true;
          }
        }
        break;
      }
    }

    if (lineEnd === -1) {
      break;
    }

    const line = buffer.slice(pos, lineEnd);
    pos = lineEnd + delimiterLength;

    if (line === "") {
      if (state.currentData !== "") {
        onEvent({
          event: state.currentEvent || undefined,
          data: state.currentData,
          id: state.currentId || undefined,
        });
        if (state.currentId) {
          lastId = state.currentId;
        }
        state.currentEvent = "";
        state.currentData = "";
        state.currentId = "";
      }
      continue;
    }

    if (line.startsWith(":")) {
      // SSE comment / keep-alive ping
      continue;
    }

    if (line.startsWith("event:")) {
      state.currentEvent = line.startsWith("event: ") ? line.slice(7).trim() : line.slice(6).trim();
    } else if (line.startsWith("data:")) {
      // WHATWG SSE: remove a single leading space after colon if present
      const dataContent = line.startsWith("data: ") ? line.slice(6) : line.slice(5);
      state.currentData = state.currentData !== "" ? `${state.currentData}\n${dataContent}` : dataContent;
    } else if (line.startsWith("id:")) {
      state.currentId = (line.startsWith("id: ") ? line.slice(4) : line.slice(3)).trim();
    }
  }

  return {
    remainingBuffer: buffer.slice(pos),
    lastDispatchedId: lastId,
  };
}


export class XhrSseClient implements ISseClient {
  private readonly xhrFactory: () => XMLHttpRequest;
  private readonly maxBufferLength: number;

  constructor(options?: XhrSseClientOptions) {
    this.xhrFactory =
      options?.xhrFactory ??
      (() => {
        if (typeof XMLHttpRequest !== "undefined") {
          return new XMLHttpRequest();
        }
        throw new Error("XMLHttpRequest is not available in current environment.");
      });
    this.maxBufferLength = options?.maxBufferLength ?? DEFAULT_MAX_SSE_BUFFER_LENGTH;
  }

  public connect(
    url: string,
    headers: Record<string, string>,
    onEvent: SseEventHandler,
    onError: SseErrorHandler
  ): ISseConnection {
    let closed = false;
    let xhr: XMLHttpRequest | null = null;
    let currentProcessedOffset = 0;
    let lineBuffer = "";
    const parserState: SseParserState = {
      currentEvent: "",
      currentData: "",
      currentId: "",
      discardNextLf: false,
    };
    let lastDispatchedId = "";

    const openConnection = (requestUrl: string, requestHeaders: Record<string, string>) => {
      try {
        xhr = this.xhrFactory();
      } catch (err) {
        if (!closed) {
          closed = true;
          onError(err);
        }
        return;
      }

      currentProcessedOffset = 0;
      lineBuffer = "";
      parserState.currentEvent = "";
      parserState.currentData = "";
      parserState.currentId = "";

      parserState.discardNextLf = false;
      xhr.open("GET", requestUrl, true);
      xhr.setRequestHeader("Accept", "text/event-stream");

      for (const [key, val] of Object.entries(requestHeaders)) {
        xhr.setRequestHeader(key, val);
      }

      if (lastDispatchedId && !requestHeaders["Last-Event-ID"] && !requestHeaders["last-event-id"]) {
        xhr.setRequestHeader("Last-Event-ID", lastDispatchedId);
      }

      const checkHttpStatus = (currentXhr: XMLHttpRequest): boolean => {
        let status = 0;
        let statusText = "";
        try {
          status = currentXhr.status;
          statusText = currentXhr.statusText || "";
        } catch {
          return false;
        }

        if (status === 401 || status === 403) {
          closed = true;
          currentXhr.onreadystatechange = null;
          currentXhr.onprogress = null;
          currentXhr.onerror = null;
          try {
            currentXhr.abort();
          } catch {}
          onError(new ApiError(status, statusText || "Unauthorized"));
          return true;
        }

        if (status >= 400) {
          closed = true;
          currentXhr.onreadystatechange = null;
          currentXhr.onprogress = null;
          currentXhr.onerror = null;
          try {
            currentXhr.abort();
          } catch {}
          onError(new ApiError(status, statusText || "HTTP Error"));
          return true;
        }

        return false;
      };

      const processNewText = () => {
        if (closed || !xhr) return;

        if (xhr.readyState >= 2) {
          if (checkHttpStatus(xhr)) return;
        }

        const fullText = xhr.responseText || "";
        if (fullText.length <= currentProcessedOffset) {
          return;
        }

        const chunk = fullText.slice(currentProcessedOffset);
        currentProcessedOffset = fullText.length;

        lineBuffer += chunk;
        const parseResult = parseSseBuffer(lineBuffer, parserState, onEvent);
        lineBuffer = parseResult.remainingBuffer;
        if (parseResult.lastDispatchedId) {
          lastDispatchedId = parseResult.lastDispatchedId;
        }

        // Memory protection: if responseText reaches maxBufferLength, smoothly reconnect
        if (fullText.length >= this.maxBufferLength && !closed) {
          const oldXhr = xhr;
          oldXhr.onreadystatechange = null;
          oldXhr.onprogress = null;
          oldXhr.onerror = null;
          try {
            oldXhr.abort();
          } catch {}

          let nextUrl = url;
          if (lastDispatchedId && /[?&]since=\d+/.test(nextUrl)) {
            nextUrl = nextUrl.replace(/([?&]since=)\d+/, `$1${encodeURIComponent(lastDispatchedId)}`);
          }
          openConnection(nextUrl, headers);
        }
      };

      xhr.onprogress = () => {
        processNewText();
      };

      xhr.onreadystatechange = () => {
        if (closed || !xhr) return;

        if (xhr.readyState >= 2) {
          if (checkHttpStatus(xhr)) return;
        }

        if (xhr.readyState === 3 || xhr.readyState === 4) {
          processNewText();
        }

        if (xhr.readyState === 4) {
          if (!closed) {
            closed = true;
            // Remote ended stream (e.g. server restarted or socket closed)
            onError(new Error("SSE connection ended by server."));
          }
        }
      };

      xhr.onerror = () => {
        if (!closed) {
          closed = true;
          onError(new Error("SSE network error occurred."));
        }
      };

      try {
        xhr.send();
      } catch (err) {
        if (!closed) {
          closed = true;
          onError(err);
        }
      }
    };

    openConnection(url, headers);

    return {
      close: () => {
        closed = true;
        if (xhr) {
          xhr.onreadystatechange = null;
          xhr.onprogress = null;
          xhr.onerror = null;
          try {
            xhr.abort();
          } catch {}
          xhr = null;
        }
      },
    };
  }
}

/**
 * Fallback Fetch-based SSE client for platforms/tests without XMLHttpRequest.
 */
export class FetchSseClient implements ISseClient {
  constructor(private readonly fetchFn: typeof fetch = globalThis.fetch) {}

  public connect(
    url: string,
    headers: Record<string, string>,
    onEvent: SseEventHandler,
    onError: SseErrorHandler
  ): ISseConnection {
    const controller = new AbortController();

    (async () => {
      try {
        const response = await this.fetchFn(url, {
          headers: {
            Accept: "text/event-stream",
            ...headers,
          },
          signal: controller.signal,
        });

        if (!response.ok) {
          onError(new ApiError(response.status, response.statusText));
          return;
        }

        if (!response.body) {
          if (!controller.signal.aborted) {
            onError(new Error("SSE connection ended by server."));
          }
          return;
        }

        const reader = response.body.getReader();
        const decoder = new TextDecoder();
        let buffer = "";
        const parserState: SseParserState = {
          currentEvent: "",
          currentData: "",
          currentId: "",
          discardNextLf: false,
        };

        while (!controller.signal.aborted) {
          const { done, value } = await reader.read();
          if (done) break;

          buffer += decoder.decode(value, { stream: true });
          const parseResult = parseSseBuffer(buffer, parserState, onEvent);
          buffer = parseResult.remainingBuffer;
        }

        if (!controller.signal.aborted) {
          onError(new Error("SSE connection ended by server."));
        }
      } catch (err) {
        if (!controller.signal.aborted) {
          onError(err);
        }
      }
    })();

    return {
      close: () => controller.abort(),
    };
  }
}

/**
 * Returns default SSE client: XhrSseClient when XMLHttpRequest exists, otherwise FetchSseClient.
 */
export function createDefaultSseClient(fetchFn?: typeof fetch): ISseClient {
  if (typeof XMLHttpRequest !== "undefined") {
    return new XhrSseClient();
  }
  return new FetchSseClient(fetchFn);
}
