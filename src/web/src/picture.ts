import { ConceptError, type PictureUpload } from "./ai";

/** The longest side a Picture is sent at: enough for the model to tell a flower's species, and far fewer tokens. */
const LONGEST_SIDE = 1536;

/** A Picture, ready to send, and a preview of it for the page. Revoke the preview once it is no longer shown. */
export interface ChosenPicture {
  upload: PictureUpload;
  preview: string;
  name: string;
}

/**
 * Makes a picture the reader chose small enough to send: no side longer than {@link LONGEST_SIDE}, as a JPEG. Its
 * metadata, such as where a photo was taken, is left behind, as only its pixels are drawn.
 */
export async function resizedImage(file: File): Promise<Blob> {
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
  // A transparent picture shows on white, as JPEG has no transparency.
  context.fillStyle = "#fff";
  context.fillRect(0, 0, canvas.width, canvas.height);
  context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
  bitmap.close();
  const blob = await new Promise<Blob | null>((done) =>
    canvas.toBlob(done, "image/jpeg", 0.85),
  );
  if (!blob)
    throw new ConceptError(
      "That picture can't be read here. Try a JPEG or PNG.",
    );
  return blob;
}

export async function choosePicture(file: File): Promise<ChosenPicture> {
  const blob = await resizedImage(file);
  return {
    upload: { mediaType: "image/jpeg", data: await base64Of(blob) },
    preview: URL.createObjectURL(blob),
    name: file.name,
  };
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
