# The web app from a private bucket, and /api from the load balancer, on one address. Keeping one
# address means the session cookie just works, the same as Vite's proxy does locally.

resource "aws_s3_bucket" "web" {
  bucket = "${local.prefix}-web-${local.account_id}"
}

resource "aws_s3_bucket_public_access_block" "web" {
  bucket                  = aws_s3_bucket.web.id
  block_public_acls       = true
  block_public_policy     = true
  ignore_public_acls      = true
  restrict_public_buckets = true
}

resource "aws_cloudfront_origin_access_control" "web" {
  name                              = "${local.prefix}-web"
  origin_access_control_origin_type = "s3"
  signing_behavior                  = "always"
  signing_protocol                  = "sigv4"
}

data "aws_iam_policy_document" "web_bucket" {
  statement {
    actions   = ["s3:GetObject"]
    resources = ["${aws_s3_bucket.web.arn}/*"]

    principals {
      type        = "Service"
      identifiers = ["cloudfront.amazonaws.com"]
    }

    condition {
      test     = "StringEquals"
      variable = "AWS:SourceArn"
      values   = [aws_cloudfront_distribution.main.arn]
    }
  }
}

resource "aws_s3_bucket_policy" "web" {
  bucket = aws_s3_bucket.web.id
  policy = data.aws_iam_policy_document.web_bucket.json
}

resource "aws_acm_certificate" "web" {
  provider                  = aws.us_east_1
  domain_name               = var.domain_name
  subject_alternative_names = var.redirect_domain_names
  validation_method         = "DNS"

  lifecycle {
    create_before_destroy = true
  }
}

resource "aws_acm_certificate_validation" "web" {
  provider        = aws.us_east_1
  certificate_arn = aws_acm_certificate.web.arn
}

# Visitors on a redirect address, such as the bare pitchdex.ai, move to the main one, keeping
# their path and query. CloudFront's own *.cloudfront.net address isn't redirected, so a new
# environment can be tried there before its DNS changes. Then addresses like /campaigns/123 are
# pages in the web app rather than files, so they get its index.html, and the app's router takes
# it from there.
resource "aws_cloudfront_function" "spa_routes" {
  name    = "${local.prefix}-spa-routes"
  runtime = "cloudfront-js-2.0"
  publish = true
  code    = <<-EOT
    function query(params) {
      var parts = [];
      for (var name in params) {
        var param = params[name];
        var values = param.multiValue ? param.multiValue : [param];
        for (var i = 0; i < values.length; i++) {
          parts.push(values[i].value === "" ? name : name + "=" + values[i].value);
        }
      }
      return parts.length ? "?" + parts.join("&") : "";
    }

    var redirectHosts = ${jsonencode(var.redirect_domain_names)};

    function handler(event) {
      var request = event.request;
      var host = request.headers.host ? request.headers.host.value : "";
      if (redirectHosts.indexOf(host) !== -1) {
        return {
          statusCode: 301,
          statusDescription: "Moved Permanently",
          headers: {
            location: { value: "https://${var.domain_name}" + request.uri + query(request.querystring) },
          },
        };
      }
      if (!request.uri.includes(".")) {
        request.uri = "/index.html";
      }
      return request;
    }
  EOT
}

data "aws_cloudfront_cache_policy" "disabled" {
  name = "Managed-CachingDisabled"
}

data "aws_cloudfront_cache_policy" "optimized" {
  name = "Managed-CachingOptimized"
}

# Everything the visitor sent, cookies included, except Host: the load balancer's certificate
# is for its own name.
data "aws_cloudfront_origin_request_policy" "all_viewer" {
  name = "Managed-AllViewerExceptHostHeader"
}

data "aws_cloudfront_response_headers_policy" "security" {
  name = "Managed-SecurityHeadersPolicy"
}

resource "aws_cloudfront_distribution" "main" {
  enabled             = true
  comment             = local.prefix
  aliases             = concat([var.domain_name], var.redirect_domain_names)
  default_root_object = "index.html"
  http_version        = "http2and3"
  price_class         = "PriceClass_100"

  origin {
    origin_id                = "web"
    domain_name              = aws_s3_bucket.web.bucket_regional_domain_name
    origin_access_control_id = aws_cloudfront_origin_access_control.web.id
  }

  # The private load balancer, through the VPC origin. The name is only checked against the load
  # balancer's certificate: CloudFront finds the load balancer through the VPC origin, not DNS.
  origin {
    origin_id   = "api"
    domain_name = var.backend_domain_name

    custom_header {
      name  = "X-Origin-Verify"
      value = random_password.origin_header.result
    }

    vpc_origin_config {
      vpc_origin_id = aws_cloudfront_vpc_origin.api.id
      # Longer than the API's own 30-second limit on calls to Unipile.
      origin_read_timeout = 60
    }
  }

  default_cache_behavior {
    target_origin_id           = "web"
    viewer_protocol_policy     = "redirect-to-https"
    allowed_methods            = ["GET", "HEAD", "OPTIONS"]
    cached_methods             = ["GET", "HEAD"]
    compress                   = true
    cache_policy_id            = data.aws_cloudfront_cache_policy.optimized.id
    response_headers_policy_id = data.aws_cloudfront_response_headers_policy.security.id

    function_association {
      event_type   = "viewer-request"
      function_arn = aws_cloudfront_function.spa_routes.arn
    }
  }

  ordered_cache_behavior {
    path_pattern               = "/api/*"
    target_origin_id           = "api"
    viewer_protocol_policy     = "https-only"
    allowed_methods            = ["DELETE", "GET", "HEAD", "OPTIONS", "PATCH", "POST", "PUT"]
    cached_methods             = ["GET", "HEAD"]
    compress                   = true
    cache_policy_id            = data.aws_cloudfront_cache_policy.disabled.id
    origin_request_policy_id   = data.aws_cloudfront_origin_request_policy.all_viewer.id
    response_headers_policy_id = data.aws_cloudfront_response_headers_policy.security.id
  }

  restrictions {
    geo_restriction {
      restriction_type = "none"
    }
  }

  viewer_certificate {
    acm_certificate_arn      = aws_acm_certificate_validation.web.certificate_arn
    ssl_support_method       = "sni-only"
    minimum_protocol_version = "TLSv1.2_2021"
  }
}
