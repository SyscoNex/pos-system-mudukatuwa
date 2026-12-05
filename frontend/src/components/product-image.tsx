"use client";

import { ImageIcon } from "lucide-react";
import Image from "next/image";
import { useEffect, useState } from "react";

export function ProductImage({
  id,
  context,
  large = false,
  card = false,
  file,
}: {
  id?: string;
  context: string;
  large?: boolean;
  card?: boolean;
  file?: File | null;
}) {
  const [loaded, setLoaded] = useState<{ file: File; url: string }>();
  const preview = loaded && loaded.file === file ? loaded.url : undefined;
  useEffect(() => {
    if (
      !file ||
      file.size > 2 * 1024 * 1024 ||
      !["image/png", "image/jpeg"].includes(file.type)
    )
      return;
    const reader = new FileReader();
    reader.onload = () => {
      if (typeof reader.result === "string")
        setLoaded({ file, url: reader.result });
    };
    reader.readAsDataURL(file);
    return () => {
      if (reader.readyState === FileReader.LOADING) reader.abort();
    };
  }, [file]);
  return (
    <span
      className={
        card
          ? "product-image product-image-card"
          : large
            ? "product-image product-image-large"
            : "product-image"
      }
      aria-hidden="true"
    >
      <ImageIcon size={card ? 38 : large ? 24 : 17} />
      {/* The private same-origin image endpoint needs the browser session cookie. */}
      {(preview || id) && (
        <Image
          fill
          unoptimized
          key={preview || id}
          src={
            preview ||
            "/api/v1/catalog/products/" +
              id +
              "/image?context=" +
              encodeURIComponent(context)
          }
          alt=""
          loading={large ? "eager" : "lazy"}
          onError={(e) => {
            e.currentTarget.hidden = true;
          }}
        />
      )}
    </span>
  );
}
