import {
  ConceptError,
  journeyAssets,
  type JourneyView,
  type PictureUpload,
} from "./ai";

/** The longest side a Picture is sent at: enough for the model to tell a flower's species, and far fewer tokens. */
const LONGEST_SIDE = 1536;

/** A Picture, ready to send, and a preview of it for the page. Revoke the preview once it is no longer shown. */
export interface ChosenPicture {
  keep: boolean;
  image: Blob;
  upload: PictureUpload;
  preview: string;
  name: string;
}

/**
 * Makes a picture the reader chose small enough to send: no side longer than {@link LONGEST_SIDE}, in the browser. Its
 * metadata, such as where a photo was taken, is left behind, as only its pixels are drawn.
 */
async function resizedImage(
  file: File,
  format: "image/jpeg" | "image/webp",
): Promise<Blob> {
  if (!file.type.startsWith("image/"))
    throw new ConceptError("That isn't a picture. Choose a photo or an image.");
  let bitmap: ImageBitmap;
  try {
    bitmap = await createImageBitmap(file);
  } catch {
    throw new ConceptError(
      "That picture can't be read here. Try a JPEG or PNG.",
    );
  }
  const scale = Math.min(
    1,
    LONGEST_SIDE / Math.max(bitmap.width, bitmap.height),
  );
  const canvas = document.createElement("canvas");
  canvas.width = Math.max(1, Math.round(bitmap.width * scale));
  canvas.height = Math.max(1, Math.round(bitmap.height * scale));
  const context = canvas.getContext("2d")!;
  if (format === "image/jpeg") {
    // A transparent picture shows on white, as JPEG has no transparency.
    context.fillStyle = "#fff";
    context.fillRect(0, 0, canvas.width, canvas.height);
  }
  context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
  bitmap.close();
  const encode = (type: string) =>
    new Promise<Blob | null>((done) => canvas.toBlob(done, type, 0.85));
  // Unsupported canvas formats normally produce PNG. Retry explicitly if encoding returned null.
  const blob =
    (await encode(format)) ??
    (format === "image/webp" ? await encode("image/png") : null);
  if (!blob)
    throw new ConceptError(
      "That picture can't be read here. Try a JPEG or PNG.",
    );
  return blob;
}

export async function assetImage(file: File): Promise<File> {
  const blob = await resizedImage(file, "image/webp");
  const extension = blob.type === "image/webp" ? "webp" : "png";
  const stem = file.name.replace(/\.[^.]+$/, "") || "image";
  return new File([blob], `${stem}.${extension}`, { type: blob.type });
}

export async function choosePicture(file: File): Promise<ChosenPicture> {
  const blob = await resizedImage(file, "image/jpeg");
  return {
    keep: false,
    image: blob,
    upload: { mediaType: "image/jpeg", data: await base64Of(blob) },
    preview: URL.createObjectURL(blob),
    name: file.name,
  };
}

/** Creation already succeeded. Never retry it because the separate Asset upload failed. */
export async function keepPicture(
  journey: JourneyView,
  picture?: ChosenPicture | null,
) {
  if (!picture?.keep) return;
  try {
    await journeyAssets(journey.id).add(
      new File([picture.image], "picture.jpg", { type: picture.image.type }),
      "Starting picture",
      journey.rootId,
    );
  } catch (error) {
    const reason =
      error instanceof ConceptError ? error.message : "The upload failed.";
    window.alert(
      `Your journey was created, but the picture wasn’t saved. ${reason} You can add it from Assets on the starting Concept.`,
    );
  }
}

async function base64Of(blob: Blob): Promise<string> {
  const bytes = new Uint8Array(await blob.arrayBuffer());
  let binary = "";
  for (let i = 0; i < bytes.length; i += 0x8000)
    binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(binary);
}

/** The first picture among what was pasted or dropped, if there is one. */
export const pictureIn = (files: FileList | null | undefined) =>
  [...(files ?? [])].find((f) => f.type.startsWith("image/"));
