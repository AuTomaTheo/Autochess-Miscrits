#version 330 core
in vec3 FragPos;
in vec3 Normal;
in vec3 VertexColor;
in vec2 TexCoord;

out vec4 FragColor;

uniform vec3 uLightDir;
uniform vec3 uLightColor;
uniform vec3 uObjectColor;
uniform sampler2D uBaseColorTexture;

void main()
{
    vec3 norm = normalize(Normal);
    float diff = max(dot(norm, normalize(-uLightDir)), 0.0);
    vec3 diffuse = diff * uLightColor;
    vec3 ambient = 0.3 * uLightColor;
    vec3 texColor = texture(uBaseColorTexture, TexCoord).rgb;
    vec3 baseColor = texColor * VertexColor * uObjectColor;
    vec3 result = (ambient + diffuse) * baseColor;
    FragColor = vec4(result, 1.0);
}
