// A refusal by the API, with the error code it names, so a failure is reported as what it is and not guessed from text.
export class ApiError extends Error {
  constructor(readonly status: number, readonly code: string | null) { super(`Internal API rejected request (${status}${code ? ` ${code}` : ""})`); }
}
export class SourceDownloadError extends Error {
  constructor(fileName: string, status: number) {
    super(`Could not download ${fileName} (HTTP ${status})`);
  }
}

/** Export ZIP packages the final video that was approved: when it is not there at that version, the export fails, nothing is rendered again. */
export class FinalVideoUnavailableError extends Error {
  constructor(detail: string) { super(`The approved final video is unavailable: ${detail}`); }
}

// What the API is told when a job stops. Only a failure of an AI scene is reported as one: a Standard video has none.
export function failureCode(error: unknown, duringAiShot: boolean): string {
  if (error instanceof SourceDownloadError) return "SourceDownloadFailed";
  if (error instanceof FinalVideoUnavailableError) return "FinalVideoUnavailable";
  if (!duringAiShot) return "MediaProcessingFailed";
  if (!(error instanceof ApiError)) return "AiShotFailed";
  if (error.code === "VeoSubmissionUncertain" || error.code === "AiVideoSubmissionUncertain" || error.code === "SourceChanged") return error.code;
  // Over quota or a temporary provider error: nothing was made or billed, so the API waits before trying again.
  if (error.code === "VeoBusy" || error.code === "AiVideoProviderBusy") return "AiVideoBusy";
  return error.status === 400 ? "AiShotRejected" : "AiShotFailed";
}
