import UIKit

enum ImageUploader {
    /// Downsizes and re-encodes a picked image so it fits the server limits.
    static func jpeg(from data: Data, maxSide: CGFloat = 1200, quality: CGFloat = 0.85) -> Data? {
        guard let image = UIImage(data: data) else {
            return nil
        }
        let longest = max(image.size.width, image.size.height)
        let scale = longest > maxSide ? maxSide / longest : 1
        let target = CGSize(width: image.size.width * scale, height: image.size.height * scale)
        guard target.width > 0, target.height > 0 else {
            return nil
        }

        let format = UIGraphicsImageRendererFormat.default()
        format.scale = 1
        let renderer = UIGraphicsImageRenderer(size: target, format: format)
        let resized = renderer.image { _ in
            image.draw(in: CGRect(origin: .zero, size: target))
        }
        return resized.jpegData(compressionQuality: quality)
    }
}
