Shader "Custom/InvisibleMask" {
	Properties {
	}
	SubShader {
		Tags { "Queue" = "Geometry+1" "RenderType" = "Opaque" }
		Pass {
			Blend Zero One, Zero One
			ZWrite Off
			ColorMask 0
		}
	}
}
